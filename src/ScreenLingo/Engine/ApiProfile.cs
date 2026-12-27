using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace ScreenLingo.Engine;

internal sealed record ApiProfile(string Provider, string BaseUrl, string Model, string Protocol)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; init; }
    internal bool IsNamed => Guid.TryParseExact(Provider,"N",out _);
    internal string Address => NormalizeAddress();
    internal string Service => Address switch
    {
        "https://api.openai.com/v1" => "openai",
        "https://api.deepseek.com" or "https://api.deepseek.com/v1" => "deepseek",
        _ => "custom"
    };
    internal string WireProtocol => Protocol == "auto" ? Service == "custom" ? "chat" : "responses" : Protocol;
    internal static ApiProfile New() => new(Guid.NewGuid().ToString("N"),"","","auto");
    public static ApiProfile Default(string provider) => provider switch
    {
        "openai" => new(provider, "https://api.openai.com/v1", "gpt-4.1-mini", "responses"),
        "deepseek" => new(provider, "https://api.deepseek.com", "deepseek-flash", "responses"),
        "custom" => new(provider, "", "", "chat"),
        _ => throw new TranslationException("请选择支持的 API 服务。")
    };

    [JsonIgnore]
    public string Label => Name ?? Provider switch
    {
        "openai" => "OpenAI",
        "deepseek" => "DeepSeek",
        "custom" => "自定义兼容服务",
        _ => Uri.TryCreate(BaseUrl,UriKind.Absolute,out var uri) ? uri.Host : "新配置"
    };

    [JsonIgnore]
    public Uri Endpoint
    {
        get
        {
            string address = NormalizeAddress();
            if (WireProtocol is not ("responses" or "chat")) throw new TranslationException("请求协议无效。");
            string path = WireProtocol == "responses" ? "/responses" : "/chat/completions";
            return new Uri(address + path, UriKind.Absolute);
        }
    }

    [JsonIgnore]
    public string CredentialTarget
    {
        get
        {
            // Validate the destination even for built-in providers before selecting a stored key.
            string address = NormalizeAddress();
            return Provider switch
            {
                "openai" => "ScreenLingo/OpenAI",
                "deepseek" => "ScreenLingo/DeepSeek",
                _ when IsNamed => "ScreenLingo/Profile/" + Provider + "/" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(address))),
                _ => "ScreenLingo/Custom/" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(address)))
            };
        }
    }

    internal void CheckPublicFields(string key)
    {
        if (ApiCredential.ContainsKey(Name, key) || ApiCredential.ContainsKey(Model, key) ||
            (key.Length >= 8 && BaseUrl.Contains(key, StringComparison.OrdinalIgnoreCase)))
            throw new TranslationException("配置名称、服务基址或模型名称中包含 API 密钥。请移除后重试。");
    }

    public ApiProfile Validate()
    {
        string address = NormalizeAddress();
        if (Name != null && (Name.Length > 48 || Name.Any(char.IsControl) || Name.Split(' ').Any(LooksLikeKey)))
            throw new TranslationException("请检查配置名称，勿填写密钥。");
        if (Protocol is not ("chat" or "responses" or "auto"))
            throw new TranslationException("请选择 Responses 或 Chat Completions 协议。");
        string model = Model?.Trim(' ') ?? "";
        if (!IsValidModel(model))
            throw new TranslationException("请填写有效的模型名称。请勿在模型栏填写网址或密钥。");
        return this with { BaseUrl = address, Model = model };
    }

    public static bool IsValidModel(string model) =>
        model is { Length: > 0 and <= 256 } && char.IsAsciiLetterOrDigit(model[0]) &&
        model.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':' or '/') &&
        model.Split('/').All(part => part is not ("" or "." or "..")) &&
        !model.Split('/', ':', '.').Any(LooksLikeKey);

    private static bool LooksLikeKey(string text) =>
        text.StartsWith("sk-", StringComparison.OrdinalIgnoreCase) ||
        text.StartsWith("sk_", StringComparison.OrdinalIgnoreCase) ||
        text.StartsWith("gsk_", StringComparison.OrdinalIgnoreCase) ||
        text.StartsWith("AIzaSy", StringComparison.Ordinal);

    private string NormalizeAddress()
    {
        if (!IsNamed && Provider is not ("openai" or "deepseek" or "custom"))
            throw new TranslationException("无效的配置标识。");
        string raw = BaseUrl?.Trim(' ') ?? "";
        const string prefix = "https://";
        // Inspect the original spelling before Uri can collapse dot segments, normalize
        // backslashes, unescape text or silently change noncanonical IP notation.
        if (raw.Length > 2048 || !raw.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            raw.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '_' or '~' or ':' or '/' or '[' or ']')) ||
            !Uri.TryCreate(raw, UriKind.Absolute, out var uri) || uri.Port == 0 ||
            uri.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6))
            throw InvalidAddress();

        int slash = raw.IndexOf('/', prefix.Length);
        string authority = slash < 0 ? raw[prefix.Length..] : raw[prefix.Length..slash];
        if (!authority.Equals(uri.Authority, StringComparison.OrdinalIgnoreCase) &&
            !(uri.IsDefaultPort && authority.Equals(uri.Authority + ":443", StringComparison.OrdinalIgnoreCase)))
            throw InvalidAddress();

        if (uri.HostNameType == UriHostNameType.Dns &&
            (uri.Host.Length > 253 || uri.Host.Split('.').Any(label =>
                label.Length is 0 or > 63 || label[0] == '-' || label[^1] == '-' ||
                label.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-') || LooksLikeKey(label))))
            throw InvalidAddress();

        string path = slash < 0 ? "" : raw[slash..].TrimEnd('/');
        if (path.Length != 0)
        {
            foreach (string part in path[1..].Split('/'))
            {
                if (part is "" or "." or ".." || part.IndexOfAny([':', '[', ']']) >= 0 ||
                    part.Split('.').Any(LooksLikeKey) ||
                    part.ToLowerInvariant() is "key" or "api-key" or "api_key" or "apikey" or "token"
                        or "access_token" or "access-token" or "bearer" or "secret")
                    throw InvalidAddress();
            }
            string delimited = path + "/";
            if (delimited.Contains("/responses/", StringComparison.OrdinalIgnoreCase) ||
                delimited.Contains("/chat/completions/", StringComparison.OrdinalIgnoreCase))
                throw new TranslationException("基址中请勿填写 /responses 或 /chat/completions，程序会按协议追加。");
        }

        string canonical = prefix + uri.Authority + path;
        if (!IsNamed && Provider != "custom" && canonical != Default(Provider).BaseUrl)
            throw new TranslationException("原有配置的地址已更改，请另存为新配置。");
        return canonical;
    }

    private static TranslationException InvalidAddress() =>
        new("请填写有效的 HTTPS 服务基址，只包含主机、可选端口和路径。请勿加入密钥、账号、查询参数或片段。");
}
