using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ScreenLingo.Engine;

namespace ScreenLingo.Checks;

internal static class ProfileChecks
{
    private static void Check(bool valid, string test)
    {
        if (!valid) throw new InvalidOperationException("API 配置测试失败：" + test);
    }

    private static void Reject(Func<object> action, string test)
    {
        try { _ = action(); }
        catch (TranslationException ex)
        {
            Check(!ex.Message.Contains("sk-offline-test"), "错误不得回显输入");
            return;
        }
        throw new InvalidOperationException("未拒绝无效 API 配置：" + test);
    }

    public static void Run()
    {
        var open = ApiProfile.Default("openai").Validate();
        var deep = ApiProfile.Default("deepseek").Validate();
        var blank = ApiProfile.Default("custom");
        Check(open.CredentialTarget == "ScreenLingo/OpenAI" && open.Model == "gpt-4.1-mini" &&
            open.Endpoint.AbsoluteUri == "https://api.openai.com/v1/responses", "OpenAI 默认值和历史凭据");
        Check(deep.CredentialTarget == "ScreenLingo/DeepSeek" && deep.Model == "deepseek-flash" &&
            deep.Endpoint.AbsoluteUri == "https://api.deepseek.com/responses", "DeepSeek 默认值");
        Check(blank.Model == "" && blank.BaseUrl == "" && blank.Protocol == "chat", "自定义初始状态");
        Reject(() => blank.Validate(), "空地址");
        Reject(() => ApiProfile.Default("other"), "未知服务");
        Reject(() => (open with { Protocol = "unknown" }).Endpoint, "未知协议");
        Check((open with { BaseUrl = "HTTPS://API.OPENAI.COM:443/v1/" }).Validate() == open, "固定地址规范化");

        foreach (var provider in new[] { open, deep })
        {
            foreach (string address in new[] { "https://example.test", provider.BaseUrl + "/extra",
                provider.BaseUrl.Replace(".com", ".com.example.test"), provider.BaseUrl.Replace(".com", ".com:444") })
            {
                var spoofed = provider with { BaseUrl = address };
                Reject(() => spoofed.Endpoint, "固定地址篡改");
                Reject(() => spoofed.CredentialTarget, "凭据选择前验证地址");
            }
        }

        var raw = blank with { BaseUrl = " HTTPS://Gateway.Example:443/Team/v1/ ", Model = "org/vision-1.2:free" };
        var gateway = raw.Validate();
        Check(gateway.BaseUrl == "https://gateway.example/Team/v1" &&
            gateway.Endpoint.AbsoluteUri == "https://gateway.example/Team/v1/chat/completions" &&
            gateway.Validate() == gateway && raw.CredentialTarget == gateway.CredentialTarget, "自定义地址规范化");
        var alt = gateway with { Protocol = "responses", Model = "other" };
        Check(alt.Endpoint.AbsoluteUri == gateway.BaseUrl + "/responses" &&
            alt.CredentialTarget == gateway.CredentialTarget, "同一基址切换模型和协议");
        Check((gateway with { BaseUrl = "https://[::1]:8443/" }).Endpoint.AbsoluteUri ==
            "https://[::1]:8443/chat/completions", "IPv6 自定义端口且不补 v1");
        Check(gateway.CredentialTarget.EndsWith(Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(gateway.BaseUrl))), StringComparison.Ordinal), "完整基址摘要");
        foreach (string address in new[] { "https://gateway.example/team/v1", "https://gateway.example/Team",
            "https://gateway.example:8443/Team/v1", "https://different.example/Team/v1" })
            Check((gateway with { BaseUrl = address }).CredentialTarget != gateway.CredentialTarget, "路径、主机与端口隔离");
        Check((gateway with { BaseUrl = open.BaseUrl }).CredentialTarget != open.CredentialTarget,
            "自定义与固定服务凭据隔离");
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(gateway));
        Check(json.RootElement.GetPropertyCount() == 4 && json.Deserialize<ApiProfile>() == gateway &&
            !gateway.Label.Contains("gateway"), "配置序列化和服务标签");

        foreach (string address in new[]
        {
            "http://example.test", "https:///v1", "https://example.test:0", "https://example.test:70000",
            "https://user:pass@example.test", "https://@example.test", "https://example.test#",
            "https://example.test?", "https://example.test/?key=sk-offline-test",
            "https://example.test/sk-offline-test", "https://sk-offline-test.example.test",
            "https://example.test/api_key/value", "https://example.test/access_token/value",
            "https://example.test/v1/Responses/",
            "https://example.test/CHAT/Completions", "https://example.test/../other",
            "https://example.test/a//b", "https://example.test/%2e%2E/other",
            "https://example.test/%2f%2fother", "https://example.test\\other",
            "https://example.test\r\nX:", "https://ex\u0430mple.test", "https://example..test",
            "https://example.test./", "https://127.1", "https://0x7f000001"
        })
        {
            var invalid = gateway with { BaseUrl = address };
            Reject(() => invalid.Validate(), "基址");
            Reject(() => invalid.CredentialTarget, "无效基址无凭据");
        }

        foreach (string model in new[] { "", "sk-offline-test", "vendor/SK-offline-test", "a//b",
            "https://example.test", "../foo", "a/../b", "x\ny", "a b", new string('a', 257) })
            Reject(() => (gateway with { Model = model }).Validate(), "模型名称");
        Console.WriteLine("PASS API profile validation, URL normalization and credential isolation");
    }
}
