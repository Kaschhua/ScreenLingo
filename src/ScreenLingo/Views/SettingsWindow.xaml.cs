using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenLingo.Desktop;
using ScreenLingo.Engine;

namespace ScreenLingo.Views;

internal partial class SettingsWindow : Window
{
    private readonly Preferences _current;
    private Preferences _mist;
    private readonly HttpClient? _testClient;
    private readonly Func<Preferences, string?, bool, string?> _commit;
    private CancellationTokenSource? _testing;
    private readonly Func<string, bool> _hasCredential;
    private bool _loading = true;
    private bool _hasKey;
    private readonly ApiProfile[] _catalog;
    private ApiProfile _newProfile = ApiProfile.New();
    private ApiProfile Editing => _catalog.FirstOrDefault(p=>p.Provider==Profiles.SelectedValue as string) ?? _newProfile;
    private string Provider => Api.IsChecked == true ? "api" : "cli";
    private AgentCli Agent = new();
    private bool _editingJson;
    private readonly System.Collections.Generic.Dictionary<string,AgentCli> _choices = new();
    private record AgentConfig(string Id,string Path);
    private ApiProfile Draft()
    {
        var saved=Editing;
        var draft=_newProfile with { BaseUrl=BaseAddress.Text, Model=Model.Text,
            Protocol=Automatic.IsChecked==true ? "auto" : Responses.IsChecked==true ? "responses" : "chat",
            Name=string.IsNullOrWhiteSpace(ProfileName.Text) ? null : ProfileName.Text.Trim() };
        // A changed destination gets a new identity. Never reuse the selected account's secret.
        return saved!=_newProfile && draft.Address==saved.BaseUrl ? draft with { Provider=saved.Provider } : draft;
    }
    private string SourceLanguage => Japanese.IsChecked == true ? "ja" : English.IsChecked == true ? "en" : "auto";
    private string Theme => GlassStyle.IsChecked == true ? "glass" : DarkStyle.IsChecked == true ? "dark" : "light";
    private string FrameStyle => (string)FrameChoices.Children.OfType<RadioButton>().Single(b => b.IsChecked == true).Tag;

    public SettingsWindow(Preferences current, Func<Preferences, string?, bool, string?> commit,
        Func<string, bool>? hasCredential = null, HttpClient? testClient = null)
    {
        _commit = commit;
        _current = current;
        _mist = current;
        _testClient = testClient;
        _hasCredential = hasCredential ?? ApiCredential.Exists;
        InitializeComponent();
        var version = typeof(SettingsWindow).Assembly.GetName().Version!;
        VersionLabel.Text = $"v{version.ToString(version.Revision > 0 ? 4 : 3)}   ·   Windows x64";
        ServiceTab.IsChecked = true;
        (current.HasBasics ? HasBasics : Beginner).IsChecked = true;
        FoldMasteredWords.IsChecked = current.FoldMasteredWords;
        FoldMasteredGrammar.IsChecked = current.FoldMasteredGrammar;
        Agent=current.Agent;
        _choices[Agent.Id]=Agent;
        ListAgents();
        _catalog=current.Profiles ?? new[]{current.DeepSeek,current.OpenAI,current.Custom}.OfType<ApiProfile>()
            .Where(p=>p.Provider==current.Provider || p.Provider=="custom" || p!=ApiProfile.Default(p.Provider) || HasLegacyKey(p)).ToArray();
        var last=current.Provider=="cli" ? current.LastApi : current.Provider;
        Profiles.ItemsSource=_catalog.Select(p=>new { Id=p.Provider, Title=$"{p.Label}  ·  {p.Model}" })
            .Append(new {Id="",Title="新建 API 配置"}).ToArray();
        Profiles.SelectedValue=_catalog.Any(p=>p.Provider==last) ? last : _catalog.FirstOrDefault()?.Provider ?? "";
        _loading = false;
        (current.Provider == "cli" ? Cli : Api).IsChecked = true;
        (current.Language switch { "ja" => Japanese, "en" => English, _ => AutoLang }).IsChecked = true;
        SelectKey.Text = current.SelectShortcut;
        RunKey.Text = current.TranslateShortcut;
        SizeSlider.Value = current.TextSize;
        (current.DarkGlass ? NightMist : DayMist).IsChecked = true;
        ProtectText.Checked += (_, _) => PreviewCards();
        ProtectText.Unchecked += (_, _) => PreviewCards();
        Transparency.ValueChanged += (_, _) => PreviewCards();
        Softness.ValueChanged += (_, _) => PreviewCards();
        var frames = FrameChoices.Children.OfType<RadioButton>();
        (frames.FirstOrDefault(b => Equals(b.Tag, current.FrameStyle)) ?? frames.First()).IsChecked = true;
        (current.Theme switch { "glass" => GlassStyle, "dark" => DarkStyle, _ => LightStyle }).IsChecked = true;
        SourceInitialized += (_, _) => Palette.Apply(this, Theme, _mist.DarkGlass);
        Loaded += (_, _) => WindowPlacement.EnsureVisible(this);
        Closed += (_, _) => { _testing?.Cancel(); HideKey(this, EventArgs.Empty); Secret.Clear(); };
        Deactivated += HideKey;
    }

    private void OpenProject(object sender, RoutedEventArgs e)
    {
        const string project = "https://github.com/Kaschhua/ScreenLingo";
        string url = sender == FeedbackLink ? project + "/issues" : project;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ShowError("无法打开浏览器，请手动访问 " + url);
        }
    }

    private void PageChanged(object sender, RoutedEventArgs e)
    {
        ServicePage.Visibility = ServiceTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        LearningPage.Visibility = LearningTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        KeysPage.Visibility = KeysTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ViewPage.Visibility = ViewTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        AboutPage.Visibility = AboutTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Test.Visibility = ServicePage.Visibility;
        TestMessage.Visibility = TestMessage.Text.Length > 0 ? ServicePage.Visibility : Visibility.Collapsed;
        Body.ScrollToTop();
        Status.Visibility = Visibility.Collapsed;
    }

    private void RememberMist()
    {
        _mist = _mist.DarkGlass
            ? _mist with { DarkTransparency=(int)Transparency.Value, DarkSoftness=(int)Softness.Value, DarkContrast=ProtectText.IsChecked==true }
            : _mist with { MistTransparency=(int)Transparency.Value, MistSoftness=(int)Softness.Value, MistContrast=ProtectText.IsChecked==true };
    }

    private void ChangeMist(object sender, RoutedEventArgs e)
    {
        bool night = sender == NightMist;
        if (night != _mist.DarkGlass) RememberMist();
        _mist = _mist with { DarkGlass=night };
        Transparency.Value = _mist.GlassTransparency;
        Softness.Value = _mist.GlassSoftness;
        ProtectText.IsChecked = _mist.GlassContrast;
        MistScene.Background = night
            ? new LinearGradientBrush(Color.FromRgb(16,29,62), Color.FromRgb(90,73,124), 25)
            : new LinearGradientBrush(Color.FromRgb(158,191,239), Color.FromRgb(255,220,164), 25);
        SceneTint.Background = new SolidColorBrush(night ? Color.FromArgb(100,10,18,44) : Color.FromArgb(145,255,248,245));
        PreviewTheme(sender,e);
    }

    private void PreviewTheme(object sender, RoutedEventArgs e)
    {
        Palette.Apply(this, Theme, _mist.DarkGlass);
        PreviewCards();
    }

    private void PreviewCards()
    {
        GlassOptions.Visibility = Theme == "glass" ? Visibility.Visible : Visibility.Collapsed;
        TransparencyValue.Text = $"{Transparency.Value:0}%";
        SoftnessValue.Text = $"{Softness.Value:0}%";
        PreviewBlur.Radius = Softness.Value * .18;
        CardPreview.Background = Palette.MistBrush(this, (int)Transparency.Value, ProtectText.IsChecked == true);
    }

    private void ResetMist(object sender, RoutedEventArgs e)
    {
        Transparency.Value = Preferences.DefaultTransparency;
        Softness.Value = Preferences.DefaultSoftness;
        ProtectText.IsChecked = false;
    }
    private void ResetTest(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        TestMessage.Visibility = Status.Visibility = Visibility.Collapsed;
        TestMessage.Text = "";
    }

    private void ListAgents()
    {
        var previous=_loading;
        _loading=true;
        Agents.ItemsSource=AgentPreset.All.Select(p =>
        {
            bool found=false;
            try { Choice(p.Id).Resolve(); found=true; } catch (Exception) { }
            return new { p.Id, Found=found, Title=p.Label+(found ? "  ·  已找到" : "") };
        }).OrderByDescending(p=>p.Found).ToArray();
        Agents.SelectedValue=Agent.Id;
        _loading=previous;
    }

    private AgentCli Choice(string id) => _choices.TryGetValue(id,out var value) ? value :
        new AgentCli(id,Agent.Executable);

    private void AgentChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || Agents.SelectedValue is not string id) return;
        Agent=Choice(id);
        ShowAgent();
        ResetTest(sender,e);
    }

    private void RefreshAgent(object sender,RoutedEventArgs e)
    {
        ListAgents();
        ShowAgent();
        ResetTest(sender,e);
    }

    internal void SelectAgent(string id,string path)
    {
        Agent=id=="custom" ? new AgentCli(id,path) : new AgentCli(id,Agent.Executable){ OverridePath=path };
        _choices[id]=Agent;
        RefreshAgent(this,new RoutedEventArgs());
    }

    private void BrowseAgent(object sender, RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.OpenFileDialog { Title = "选择可信的 CLI 或适配程序", Filter = "应用程序 (*.exe)|*.exe" };
        if (picker.ShowDialog(this)==true) SelectAgent(AgentPreset.Match(picker.FileName).Id,picker.FileName);
    }

    private void JsonChanged(object sender,TextChangedEventArgs e)
    {
        if (_loading) return;
        _editingJson=true;
        ResetTest(sender,e);
    }

    private void ApplyJson(object sender,RoutedEventArgs e)
    {
        try
        {
            var cfg=System.Text.Json.JsonSerializer.Deserialize<AgentConfig>(AgentJson.Text);
            if (cfg?.Path==null || !AgentPreset.All.Any(p=>p.Id==cfg.Id)) throw new System.Text.Json.JsonException();
            SelectAgent(cfg.Id,cfg.Path);
        }
        catch (System.Text.Json.JsonException) { ShowError("请检查 JSON 中的 Id 和 Path。"); }
    }

    private void ShowAgent()
    {
        AgentJson.Text=System.Text.Json.JsonSerializer.Serialize(new AgentConfig(Agent.Id,Agent.Manual),
            new System.Text.Json.JsonSerializerOptions { WriteIndented=true });
        _editingJson=false;
        AgentHint.Text = Agent.Id switch
        {
            "custom" => "请浏览选择支持译读 JSON 协议的可信 .exe 适配程序。",
            "kimi" => "此预设仅测试文本讲解，不能保存为截图引擎。测试会使用账户额度。",
            _ when Agent.Experimental => "实验预设 · 测试会依次提交讲解和样图两项任务，消耗账户额度。CLI 可能访问本机文件，请先确认程序及权限。",
            _ => $"使用本机已登录的 {Agent.Label} 发送图片及讲解文本，消耗账户额度。"
        };
        if (Agent.Id is "zcode" or "opencode" or "copilot")
            AgentHint.Text += " 此预设通过命令行传入讲解原文和启用的阅读背景，可能被本机进程监控工具记录。";
        CliLocation.Text=Agent.Manual;
        try
        {
            var path=Agent.Resolve();
            CliLocation.Text=path;
            var version=System.Diagnostics.FileVersionInfo.GetVersionInfo(path).ProductVersion;
            var status=Agent.Experimental ? Agent.Verified==Agent.Stamp() ? "已验证" : "待测试" : "已找到";
            CliPath.Text=$"{status}  ·  {Agent.Label}  {version}".TrimEnd();
        }
        catch (Exception) { CliPath.Text=Agent.Id=="custom" ? "请选择适配程序" : $"未检测到 {Agent.Label}，可浏览选择程序"; }
        CliLocation.ToolTip=CliPath.ToolTip=CliLocation.Text;
        CliLocation.Visibility=string.IsNullOrEmpty(CliLocation.Text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private bool HasLegacyKey(ApiProfile p)
    {
        try { return _hasCredential(p.CredentialTarget); }
        catch (TranslationException) { return true; }
    }

    private void AddApi(object sender,RoutedEventArgs e) => Profiles.SelectedValue="";

    private void ServiceChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _loading=true;
        bool api=Provider=="api";
        CliFields.Visibility=api ? Visibility.Collapsed : Visibility.Visible;
        ApiFields.Visibility=api ? Visibility.Visible : Visibility.Collapsed;
        if (!api) ShowAgent();
        else
        {
            _newProfile=ApiProfile.New();
            var profile=Editing;
            AddProfile.IsEnabled=profile!=_newProfile;
            BaseAddress.Text=profile.BaseUrl;
            Model.Text=profile.Model;
            ProfileName.Text=profile.Name ?? "";
            (profile.Protocol switch { "chat"=>Chat, "responses"=>Responses, _=>Automatic }).IsChecked=true;
        }
        _loading=false;
        AddressChanged(sender,e);
    }

    private void RevealKey(object sender, MouseButtonEventArgs e)
    {
        if (!Reveal.CaptureMouse()) return;
        e.Handled=true;
        KeyPreview.Text=Secret.Password;
        KeyPreview.Visibility=Visibility.Visible;
    }

    private void HideKey(object? sender,EventArgs e)
    {
        KeyPreview.Text="";
        KeyPreview.Visibility=Visibility.Collapsed;
        if (Reveal.IsMouseCaptured) Reveal.ReleaseMouseCapture();
    }

    private void SecretChanged(object sender,RoutedEventArgs e)
    {
        HideKey(sender,e);
        using var password=Secret.SecurePassword;
        Reveal.IsEnabled=password.Length>0;
        Models.Visibility=Visibility.Collapsed;
        Models.ItemsSource=null;
        ResetTest(sender,e);
    }

    private sealed record ModelItem(string Title,string? Id);
    private void ChooseModel(object sender,SelectionChangedEventArgs e)
    {
        if (Models.SelectedItem is ModelItem { Id: string id }) Model.Text=id;
    }

    private string ReadKey(ApiProfile profile) => Secret.Password.Length>0 ? Secret.Password.Trim() :
        ApiCredential.Read(profile.CredentialTarget) ?? "";

    private async void FetchModels(object sender,RoutedEventArgs e)
    {
        if (_testing!=null || Forget.IsChecked==true) return;
        using var cancel=new CancellationTokenSource();
        _testing=cancel;
        Save.IsEnabled=ServiceFields.IsEnabled=false;
        Test.Content="取消获取";
        Status.Visibility=Visibility.Collapsed;
        TestMessage.Visibility=Visibility.Visible;
        TestMessage.Text="正在获取模型…";
        Models.Visibility=Visibility.Collapsed;
        try
        {
            var profile=Draft();
            var ids=await ApiEngine.ModelsAsync(profile,ReadKey(profile),_testClient,cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            Models.ItemsSource=ids.Select(id=>new ModelItem(id,id))
                .Prepend(new ModelItem($"请选择模型（{ids.Length} 个）",null)).ToArray();
            Models.SelectedIndex=0;
            Models.Visibility=Visibility.Visible;
            Models.IsDropDownOpen=IsVisible;
            TestMessage.Text="请选择支持图片输入的模型，或手动填写名称。";
        }
        catch (OperationCanceledException) { TestMessage.Text="已取消获取。"; }
        catch (TranslationException ex) { TestMessage.Text=ex.Message; }
        catch (Exception) { TestMessage.Text="获取失败，请手动填写模型名称。"; }
        finally
        {
            _testing=null;
            Save.IsEnabled=ServiceFields.IsEnabled=true;
            Test.Content="测试连接";
        }
    }

    private void ProtocolChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        ResetTest(sender, e);
        PreviewAddress();
    }

    private bool PreviewAddress()
    {
        try
        {
            EndpointText.Text = "请求地址  " + Draft().Endpoint.AbsoluteUri;
            return true;
        }
        catch (TranslationException ex)
        {
            EndpointText.Text = ex.Message;
            return false;
        }
    }

    private void AddressChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Secret.Clear();
        SecretChanged(sender,e);
        Forget.IsChecked = false;
        _hasKey = false;
        Forget.Visibility = Visibility.Collapsed;
        Test.IsEnabled = true;
        ResetTest(sender, e);
        if (Provider == "cli") return;
        Fetch.IsEnabled=Secret.IsEnabled = PreviewAddress();
        if (BaseAddress.Text.Length==0) EndpointText.Text="填写可信的 HTTPS 地址，按需保留 /v1。";
        if (!Secret.IsEnabled)
        {
            KeyHint.Text = "填写有效的服务基址后即可输入密钥。";
            return;
        }
        try
        {
            var draft=Draft();
            _hasKey = _hasCredential(draft.CredentialTarget);
            Forget.Visibility = draft.Provider!=_newProfile.Provider ? Visibility.Visible : Visibility.Collapsed;
            KeyHint.Text = _hasKey ? "本配置已保存密钥。留空沿用，输入新值可替换。"
                : Editing!=_newProfile && draft.Provider==_newProfile.Provider
                    ? "地址已更改，将另存为新配置。请重新填写密钥。"
                    : "密钥仅保存在本机 Windows 凭据管理器。";
        }
        catch (TranslationException ex)
        {
            KeyHint.Text = ex.Message;
        }
    }

    private void ForgetChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Secret.Clear();
        Fetch.IsEnabled=Secret.IsEnabled=Test.IsEnabled=BaseAddress.IsEnabled=Model.IsEnabled=Forget.IsChecked!=true;
        ResetTest(sender, e);
    }

    private void Defaults(object sender, RoutedEventArgs e)
    {
        SelectKey.Text = GlobalHotkeys.DefaultSelect;
        RunKey.Text = GlobalHotkeys.DefaultTranslate;
    }

    private void RecordShortcut(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        if (mods.HasFlag(ModifierKeys.Windows)) return;
        var name = (mods.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "") +
                   (mods.HasFlag(ModifierKeys.Alt) ? "Alt+" : "") +
                   (mods.HasFlag(ModifierKeys.Shift) ? "Shift+" : "") +
                   (key is >= Key.D0 and <= Key.D9 ? (key - Key.D0).ToString() : key.ToString());
        if (!GlobalHotkeys.TryNormalize(name, out var normalized)) return;
        ((TextBox)sender).Text = normalized;
        e.Handled = true;
    }

    private void ShowError(string message)
    {
        Status.Text = message;
        Status.Visibility = Visibility.Visible;
    }

    private string? ApiProblem()
    {
        try
        {
            if (Provider == "cli")
            {
                if (_editingJson) return "请先应用修改后的预设 JSON。";
                if (Agent.Id != "codex" || Agent.Manual.Length>0) Agent.Resolve();
                return null;
            }
            if (Forget.IsChecked == true) return null;
            var profile = Draft().Validate();
            if (Secret.Password.Length > 0) profile.CheckPublicFields(Secret.Password.Trim());
            if (profile.Service == "deepseek" && profile.Model == "deepseek-v4-pro")
                return "截图翻译需要支持图片的模型，请使用 deepseek-flash。";
            if (Secret.Password.Length == 0 && _hasKey) return null;
            return ApiCredential.IsValidKey(Secret.Password.Trim()) ? null : $"请填写有效的 {profile.Label} API 密钥。";
        }
        catch (TranslationException ex) { return ex.Message; }
    }

    private void SaveSettings(object sender, RoutedEventArgs e)
    {
        if (ApiProblem() is string problem) { ServiceTab.IsChecked = true; ShowError(problem); return; }
        if (Provider=="cli" && Agent.Experimental && (Agent.Id=="kimi" || Agent.Verified!=Agent.Stamp()))
        {
            ServiceTab.IsChecked=true;
            ShowError("请先通过文本讲解和截图测试，再保存此预设。");
            return;
        }
        if (!GlobalHotkeys.TryNormalize(SelectKey.Text, out var pick)
            || !GlobalHotkeys.TryNormalize(RunKey.Text, out var run) || (run != "" && pick == run))
        {
            KeysTab.IsChecked = true;
            ShowError("请使用两个不同的有效组合键，或清空不需要的快捷键。");
            return;
        }
        bool api = Provider != "cli";
        RememberMist();
        var selected = api ? _current.SaveProfile(Forget.IsChecked==true ? Editing : Draft(),_catalog) : _current with { Provider = "cli" };
        var updated = selected with
        {
            Agent = api ? _current.Agent : Agent,
            LastApi = api ? selected.Provider : (Profiles.SelectedValue as string is {Length:>0} id ? id : _current.LastApi),
            Language = SourceLanguage, Theme = Theme, FrameStyle = FrameStyle,
            MistTransparency = _mist.MistTransparency, MistSoftness = _mist.MistSoftness, MistContrast = _mist.MistContrast,
            DarkGlass = _mist.DarkGlass, DarkTransparency = _mist.DarkTransparency,
            DarkSoftness = _mist.DarkSoftness, DarkContrast = _mist.DarkContrast,
            HasBasics = HasBasics.IsChecked == true,
            FoldMasteredWords = FoldMasteredWords.IsChecked == true,
            FoldMasteredGrammar = FoldMasteredGrammar.IsChecked == true,
            TextSize = (int)Math.Round(SizeSlider.Value), SelectShortcut = pick, TranslateShortcut = run
        };
        string? key = api && Secret.Password.Length > 0 ? Secret.Password.Trim() : null;
        var error = _commit(updated, key, api && Forget.IsChecked == true);
        if (error != null) { ShowError(error); return; }
        DialogResult = true;
    }

    private async void TestService(object sender, RoutedEventArgs e)
    {
        if (_testing != null) { _testing.Cancel(); return; }
        if (ApiProblem() is string problem) { ShowError(problem); return; }
        Status.Visibility = Visibility.Collapsed;
        using var cancel = new CancellationTokenSource();
        _testing = cancel;
        Save.IsEnabled = ServiceFields.IsEnabled = false;
        Test.Content = "取消测试";
        TestMessage.Visibility = Visibility.Visible;
        TestMessage.Text = "正在翻译样例图…";
        try
        {
            var profile = Provider == "cli" ? null : Draft().Validate();
            if (profile==null && Agent.Experimental)
            {
                var stamp=Agent.Stamp();
                Agent=Agent with { Verified="" };
                _choices[Agent.Id]=Agent;
                ShowAgent();
                var probe=new AgentProcess(Agent,"ja",true);
                if (Agent.Id=="dsh" && !await probe.CheckHeadless(cancel.Token))
                    throw new TranslationException("此 dsh 版本缺少 headless 或权限参数。");
                TestMessage.Text="正在测试日文讲解…";
                await probe.ExplainAsync(new Translation("今日は晴れです。","今天天气晴朗。","ja"),cancel.Token);
                TestMessage.Text="文本通过，正在验证截图…";
                if (Agent.Id=="kimi") { TestMessage.Text="仅文本 · 讲解通过，当前预设未接入图片。"; return; }
                var code=Random.Shared.Next(1000,10000).ToString();
                var sample=await probe.TranslateAsync(SampleImage("ja",code),cancel.Token);
                if (!sample.Source.Normalize(System.Text.NormalizationForm.FormKC).Contains(code)
                    || !sample.Source.Contains("晴") || !sample.Zh.Any(c=>c>='一' && c<='龥') || Agent.Stamp()!=stamp)
                    throw new TranslationException("样图识别或中文译文未通过，请检查模型的图片能力。");
                Agent=Agent with { Verified=stamp };
                _choices[Agent.Id]=Agent;
                ShowAgent();
                TestMessage.Text="讲解和截图通过　"+sample.Zh;
                return;
            }
            ITranslationEngine engine = profile == null ? Agent.Create(SourceLanguage)
                : new ApiEngine(profile,ReadKey(profile),_testClient,SourceLanguage);
            var challenge=profile==null ? "" : SampleCode();
            var result = await engine.TranslateAsync(SampleImage(SourceLanguage,challenge), cancel.Token);
            if (profile!=null && (!result.Source.Normalize(System.Text.NormalizationForm.FormKC).Contains(challenge)
                || !result.Zh.Any(c=>c>='一' && c<='龥')))
                throw new TranslationException("未通过图片识别测试，请确认模型支持读图并能输出中文。");
            TestMessage.Text = "测试成功　" + result.Zh;
        }
        catch (OperationCanceledException) { TestMessage.Text = "已取消测试。"; }
        catch (TranslationException ex) { TestMessage.Text=(TestMessage.Text.StartsWith("文本通过") ? "仅文本通过 · " : "")+ex.Message; }
        catch (Exception) { TestMessage.Text = "测试失败，请检查服务设置。"; }
        finally
        {
            _testing = null;
            Save.IsEnabled = ServiceFields.IsEnabled = true;
            Test.Content = "测试连接";
        }
    }

    internal Func<string> SampleCode { get; init; } = () => Random.Shared.Next(1000,10000).ToString();
    internal static byte[] SampleImage(string language,string code="")
    {
        var text = new TextBlock
        {
            Text = language == "en" ? (code=="" ? "The sky is blue." : $"Room {code} is open.")
                : code=="" ? "今日は晴れです。" : $"晴れの日は{code}円。",
            FontSize = 30, Foreground = Brushes.Black, Background = Brushes.White,
            Padding = new Thickness(16), FontFamily = new FontFamily("Yu Gothic UI, Microsoft YaHei")
        };
        text.Measure(new Size(340, 90));
        text.Arrange(new Rect(0, 0, 340, 90));
        var image = new RenderTargetBitmap(340, 90, 96, 96, PixelFormats.Pbgra32);
        image.Render(text);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var buffer = new MemoryStream();
        png.Save(buffer);
        return buffer.ToArray();
    }
}
