using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using ScreenLingo.Engine;

namespace ScreenLingo.Desktop;

internal sealed record Preferences
{
    public string Provider { get; init; } = "cli";
    public AgentCli Agent { get; init; } = new();
    public ReadingBackground Reading { get; init; } = new();
    public string LastApi { get; init; } = "deepseek";
    public ApiProfile OpenAI { get; init; } = ApiProfile.Default("openai");
    public ApiProfile DeepSeek { get; init; } = ApiProfile.Default("deepseek");
    public ApiProfile? Custom { get; init; }
    public ApiProfile[]? Profiles { get; init; }

    internal Preferences SaveProfile(ApiProfile profile, ApiProfile[] catalog)
    {
        profile=profile.Validate();
        var others=catalog.Where(p=>p.Provider!=profile.Provider).ToArray();
        var labels=others.Where(p=>p.Model==profile.Model).Select(p=>p.Label).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var label=profile.Label;
        for (int i=2; labels.Contains(profile.Label); i++)
            profile=profile with { Name=label[..Math.Min(36,label.Length)]+" ("+i+")" };
        var entries=others.Prepend(profile).ToArray();
        return this with { Profiles=entries, Provider=profile.Provider, LastApi=profile.Provider,
            OpenAI=ApiProfile.Default("openai"), DeepSeek=ApiProfile.Default("deepseek"), Custom=null };
    }

    internal Preferences RemoveActive()
    {
        if (Profiles==null) return this with { Provider="cli" };
        var kept=Profiles.Where(p=>p.Provider!=Provider).ToArray();
        return this with { Profiles=kept, Provider="cli", LastApi=kept.FirstOrDefault()?.Provider ?? "" };
    }

    [JsonIgnore] public ApiProfile? Active => Provider == "cli" ? null : For(Provider);

    public ApiProfile For(string provider) => Profiles != null
        ? Profiles.FirstOrDefault(p=>p.Provider==provider) ?? throw new TranslationException("找不到已保存的 API 配置。")
        : provider switch
    {
        "openai" => OpenAI,
        "deepseek" => DeepSeek,
        "custom" => Custom ?? ApiProfile.Default("custom"),
        _ => throw new TranslationException("请重新选择翻译服务。")
    };

    public Preferences Select(ApiProfile profile)
    {
        var validated = profile.Validate();
        if (Profiles!=null || validated.IsNamed)
            return SaveProfile(validated, Profiles ?? (Custom==null ? [OpenAI,DeepSeek] : [OpenAI,DeepSeek,Custom]));
        return validated.Provider switch
        {
            "openai" => this with { Provider = "openai", OpenAI = validated },
            "deepseek" => this with { Provider = "deepseek", DeepSeek = validated },
            "custom" => this with { Provider = "custom", Custom = validated },
            _ => throw new TranslationException("无法保存该翻译服务。")
        };
    }
    public string Language { get; init; } = "auto";
    public string Theme { get; init; } = "light";
    public bool CompactMode { get; init; }
    // Separate the glass preset from the old flat-opacity settings in M3.6.
    public const int DefaultSoftness = 80, DefaultTransparency = 72;
    public int MistTransparency { get; init; } = DefaultTransparency;
    public int MistSoftness { get; init; } = DefaultSoftness;
    public bool MistContrast { get; init; }
    public bool DarkGlass { get; init; }
    public int DarkTransparency { get; init; } = DefaultTransparency;
    public int DarkSoftness { get; init; } = DefaultSoftness;
    public bool DarkContrast { get; init; }
    internal int GlassTransparency => DarkGlass ? DarkTransparency : MistTransparency;
    internal int GlassSoftness => DarkGlass ? DarkSoftness : MistSoftness;
    internal bool GlassContrast => DarkGlass ? DarkContrast : MistContrast;
    public string FrameStyle { get; init; } = "star";
    public int TextSize { get; init; } = 19;
    public bool Topmost { get; init; } = true;
    public bool Study { get; init; }
    public bool FixedSelection { get; init; }
    public bool HasBasics { get; init; }
    public bool FoldMasteredWords { get; init; }
    public bool FoldMasteredGrammar { get; init; }
    public bool ShowReadings { get; init; } = true;
    public string SelectShortcut { get; init; } = GlobalHotkeys.DefaultSelect;
    public string TranslateShortcut { get; init; } = GlobalHotkeys.DefaultTranslate;
    public SavedPlacement? Placement { get; init; }

    public Preferences Validate()
    {
        if (!GlobalHotkeys.TryNormalize(SelectShortcut ?? "", out var pick)) pick = "";
        if (!GlobalHotkeys.TryNormalize(TranslateShortcut ?? "", out var run) || pick == run) run = "";
        if (Agent == null || Agent.OverridePath == null || Agent.Executable == null ||
            !System.Array.Exists(AgentPreset.All,p=>p.Id==Agent.Id) ||
            OpenAI?.Provider != "openai" || DeepSeek?.Provider != "deepseek"
            || (Custom != null && Custom.Provider != "custom")
            || (Profiles == null && (Provider is not ("cli" or "openai" or "deepseek" or "custom")
                || (Provider == "custom" && Custom == null)))
            || (Profiles != null && (Profiles.Any(p=>p==null) ||
                Profiles.Select(p=>p.Provider).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=Profiles.Length ||
                (Provider!="cli" && !Profiles.Any(p=>p.Provider==Provider)))))
            throw new TranslationException("服务配置无效，请重新设置。");
        return this with
        {
            OpenAI = OpenAI.Validate(),
            Reading = Reading?.Normalize() ?? new(),
            DeepSeek = DeepSeek.Validate(),
            Custom = Custom?.Validate(),
            Profiles = Profiles?.Select(p=>p.Validate()).ToArray(),
            Language = Language is "ja" or "en" ? Language : "auto",
            Theme = Theme is "dark" or "glass" ? Theme : "light",
            MistTransparency = Math.Clamp(MistTransparency, 0, 100),
            MistSoftness = Math.Clamp(MistSoftness, 0, 100),
            DarkTransparency = Math.Clamp(DarkTransparency, 0, 100),
            DarkSoftness = Math.Clamp(DarkSoftness, 0, 100),
            FrameStyle = FrameStyle is "focus" or "bookmark" or "badge" ? FrameStyle : "star",
            TextSize = Math.Clamp(TextSize, 15, 28),
            SelectShortcut = pick, TranslateShortcut = run
        };
    }

    // Local checks only. Never start an agent or make a test request before a capture.
    internal string? ServiceProblem(Func<string, bool> hasKey)
    {
        try
        {
            if (Active is { } api)
            {
                api.Validate();
                return hasKey(api.CredentialTarget) ? null : "当前 API 配置没有可用的密钥，请在「翻译服务」中填写并保存。";
            }
            if (Agent.Id == "kimi") return "当前 CLI 仅支持文本，请切换到支持图片的翻译服务。";
            if (Agent.Experimental)
            {
                if (Agent.Verified != Agent.Stamp()) return "当前 CLI 尚未验证或已更新，请在「翻译服务」中重新测试连接并保存。";
            }
            else Agent.Resolve();
            return null;
        }
        catch (TranslationException ex) { return ex.Message; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return "无法检查当前翻译服务，请确认程序路径和访问权限。";
        }
    }

    public ITranslationEngine Engine()
    {
        string prefix = ModelOutput.BackgroundPrefix(Reading);
        return Active is { } profile ? new SavedApiEngine(profile.Validate(), Language, prefix)
            : Agent.Create(Language, prefix);
    }

    private sealed class SavedApiEngine(ApiProfile profile, string language, string prefix) : ITranslationEngine
    {
        private ApiEngine Open() => new(profile, ApiCredential.Read(profile.CredentialTarget)
            ?? throw new TranslationException($"没有可用的 {profile.Label} 密钥，请检查设置。"), sourceLanguage: language, backgroundPrefix: prefix);
        public Task<Translation> TranslateAsync(byte[] png, CancellationToken token) => Open().TranslateAsync(png, token);
        public Task<Lesson> ExplainAsync(Translation translation, CancellationToken token, bool hasBasics = false)
            => Open().ExplainAsync(translation, token, hasBasics);
    }
}

internal sealed class PreferenceStore(string path, string? legacyPath = null)
{
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenLingo");
    internal static PreferenceStore Default => new(Path.Combine(Folder, "preferences-v2.json"),
        Path.Combine(Folder, "preferences.json"));

    public Preferences Load(out string? warning)
    {
        warning = null;
        try
        {
            bool migrate = !File.Exists(path);
            string? input = migrate ? legacyPath : path;
            if (input == null || !File.Exists(input)) return new();
            if (new FileInfo(input).Length > 1048576) throw new JsonException();
            var json = File.ReadAllText(input);
            var options = JsonSerializer.Deserialize<Preferences>(json) ?? throw new JsonException();
            // Import the old independent glass flag before resolving the legacy system theme.
            using var saved = JsonDocument.Parse(json);
            var root = saved.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new JsonException();
            // M3.18 stored a required title and optional notes. Preserve both lines and the opt-in.
            if (root.TryGetProperty("Reading",out var reading) && reading.ValueKind == JsonValueKind.Object &&
                !reading.TryGetProperty("Text",out _))
            {
                string Part(string key) => reading.TryGetProperty(key,out var part) && part.ValueKind == JsonValueKind.String
                    ? part.GetString()!.Trim() : "";
                options = options with { Reading = new(Part("Title") + "\n" + Part("Notes"), options.Reading.Enabled) };
            }
            if (root.TryGetProperty("FloatingCards", out var cards) && cards.ValueKind == JsonValueKind.True)
                options = options with { Theme = "glass" };
            else if (options.Theme == "system")
                options = options with { Theme = Palette.LegacySystemTheme() };
            if (migrate)
            {
                bool api = root.TryGetProperty("UseApi", out var used) && used.ValueKind == JsonValueKind.True;
                var oldModel = root.TryGetProperty("Model", out var model) && model.ValueKind == JsonValueKind.String
                    ? model.GetString() : null;
                var openai = ApiProfile.Default("openai");
                options = options with
                {
                    Provider = api ? "openai" : "cli",
                    OpenAI = oldModel != null && ApiProfile.IsValidModel(oldModel) ? openai with { Model = oldModel } : openai,
                    DeepSeek = ApiProfile.Default("deepseek"), Custom = null
                };
            }
            return options.Validate();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or TranslationException)
        {
            warning = "偏好设置读取失败。请打开设置确认翻译服务并保存后再使用。";
            return new();
        }
    }

    public void Save(Preferences preferences)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(preferences.Validate(), new JsonSerializerOptions { WriteIndented = true }));
            if (new FileInfo(temp).Length>1048576) throw new TranslationException("配置过多，请先删除不用的配置。");
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
