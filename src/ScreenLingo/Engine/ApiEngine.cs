using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ScreenLingo.Engine;

internal sealed class ApiEngine(ApiProfile profile, string apiKey, HttpClient? client = null,
    string sourceLanguage = "auto", string backgroundPrefix = "") : ITranslationEngine
{
    private readonly ApiProfile config = profile.Validate();
    private static readonly HttpClient Shared = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10)
    })
    {
        Timeout = Timeout.InfiniteTimeSpan,
        MaxResponseContentBufferSize = 2 * 1024 * 1024
    };

    internal static async Task<string[]> ModelsAsync(ApiProfile draft, string key, HttpClient? client, CancellationToken token)
    {
        if (!ApiCredential.IsValidKey(key)) throw new TranslationException("请先填写 API 密钥。");
        draft.CheckPublicFields(key);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var request = new HttpRequestMessage(HttpMethod.Get, draft.Address + "/models");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",key);
        try
        {
            using var response = await (client ?? Shared).SendAsync(request, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
                throw new TranslationException("获取模型被拒绝，请检查密钥和账户权限。");
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false));
            var ids = doc.RootElement.GetProperty("data").EnumerateArray()
                .Where(x=>x.ValueKind==JsonValueKind.Object && x.TryGetProperty("id",out var id) && id.ValueKind==JsonValueKind.String)
                .Select(x=>x.GetProperty("id").GetString()!)
                .Where(id => !ApiCredential.ContainsKey(id, key) && ApiProfile.IsValidModel(id)).Distinct(StringComparer.Ordinal)
                .Order(StringComparer.OrdinalIgnoreCase).ToArray();
            timeout.Token.ThrowIfCancellationRequested();
            return ids.Length>0 ? ids : throw new TranslationException("未返回可选模型，请手动填写。");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { throw new TranslationException("获取模型超时，可手动填写。"); }
        catch (Exception ex) when (ex is JsonException or HttpRequestException or KeyNotFoundException or InvalidOperationException)
        { throw new TranslationException("服务未提供兼容的模型列表，请手动填写。"); }
    }

    public Task<Translation> TranslateAsync(byte[] png, CancellationToken token) =>
        RequestAsync(png, null, ModelOutput.ParseTranslation, token);

    public Task<Lesson> ExplainAsync(Translation translation, CancellationToken token, bool hasBasics = false) =>
        RequestAsync(null, translation, text => ModelOutput.ParseLesson(text, translation), token, hasBasics);

    private async Task<T> RequestAsync<T>(byte[]? png, Translation? lesson,
        Func<string, T> parse, CancellationToken token, bool hasBasics = false)
    {
        token.ThrowIfCancellationRequested();
        if (!ApiCredential.IsValidKey(apiKey)) throw new TranslationException($"请在设置中填写有效的 {config.Label} 密钥。");
        config.CheckPublicFields(apiKey);
        if (png is { Length: 0 }) throw new TranslationException("截图为空，请重新选择区域。");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        var ct = timeout.Token;
        try
        {
            // Encode the screenshot off the UI thread. Lessons never include the image or prior requests.
            var url = png is null ? null : await Task.Run(
                () => "data:image/png;base64," + Convert.ToBase64String(png), ct).ConfigureAwait(false);
            using var request = new HttpRequestMessage(HttpMethod.Post, config.Endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            request.Content = BuildContent(url, lesson, hasBasics);
            using var response = await (client ?? Shared).SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var header = response.Headers.RetryAfter;
                throw Failure((int)response.StatusCode, header?.Delta ?? (header?.Date - DateTimeOffset.UtcNow));
            }
            using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));
            ct.ThrowIfCancellationRequested();
            var root = json.RootElement;
            if (root.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null)
            {
                // Do not display raw error data, which may contain private request content.
                if (error.ValueKind == JsonValueKind.Object &&
                    error.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String)
                {
                    if (code.GetString() is "server_error" or "internal_error" or "service_unavailable") throw Failure(503);
                    if (code.GetString() is "timeout" or "request_timeout")
                        throw new TranslationException("API 服务返回超时。", LessonRetry.Timeout) { Kind = FailureKind.ServiceTimeout };
                }
                throw Failure(0);
            }
            var text = config.WireProtocol == "chat" ? ChatText(root) : OutputText(root);
            if (string.IsNullOrWhiteSpace(text)) throw new TranslationException("API 没有返回文本，请重试。", LessonRetry.Transient);
            if (ContainsResponseKey(text, apiKey))
                throw new TranslationException("服务返回内容包含当前密钥，已停止显示。请检查服务来源并更换密钥。");
            return parse(text);
        }
        catch (Exception) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
        catch (OperationCanceledException)
        {
            throw new TranslationException(timeout.IsCancellationRequested ? "本机等待 API 响应超过 90 秒。" : "API 连接超时。",
                LessonRetry.Timeout) { Kind = FailureKind.ClientTimeout };
        }
        catch (TranslationException) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw new TranslationException($"无法连接 {config.Label}，请检查网络和服务地址后重试。", LessonRetry.Transient) { Kind = FailureKind.Connection };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            throw new TranslationException("API 返回格式异常，请检查协议和模型后重试。", LessonRetry.Transient);
        }
    }

    private static bool ContainsResponseKey(string text, string key)
    {
        if (ApiCredential.ContainsKey(text, key)) return true;
        // The envelope has been decoded, but translation and lesson values are still JSON.
        if (key.Length < 8 || !text.Contains('\\')) return false;
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(text));
        while (reader.Read())
            if (reader.TokenType == JsonTokenType.String && reader.ValueIsEscaped &&
                ApiCredential.ContainsKey(reader.GetString(), key)) return true;
        return false;
    }

    private JsonContent BuildContent(string? url, Translation? lesson, bool hasBasics)
    {
        var body = new Dictionary<string, object> { ["model"] = config.Model };
        if (config.Service == "openai") body["store"] = false;
        bool chat = config.WireProtocol == "chat";
        // Skip extended reasoning on the screenshot step. Keep the provider default for lessons.
        if (config.Service == "deepseek" && lesson == null)
        {
            if (chat) body["thinking"] = new { type = "disabled" };
            else body["reasoning"] = new { effort = "none" };
        }
        var (prompt, schema) = lesson is null
            ? (ModelOutput.PromptFor(sourceLanguage), ModelOutput.TranslationSchema)
            : ModelOutput.LessonRequest(lesson, hasBasics);
        prompt = backgroundPrefix + prompt;
        if (chat) prompt = "只返回满足下列 JSON Schema 的 JSON 对象，不要 Markdown 标记。\n" + schema + "\n" + prompt;

        if (chat)
        {
            object content = url is null ? prompt : new object[]
            {
                new { type = "text", text = prompt },
                new { type = "image_url", image_url = new { url } }
            };
            body["messages"] = new[] { new { role = "user", content } };
            body["response_format"] = new { type = "json_object" };
        }
        else
        {
            var content = new List<object> { new { type = "input_text", text = prompt } };
            if (url is not null) content.Add(new { type = "input_image", image_url = url, detail = "high" });
            var format = new Dictionary<string, object>
            {
                ["type"] = "json_schema",
                ["name"] = lesson is null ? "translation" : "lesson",
                ["schema"] = JsonSerializer.Deserialize<JsonElement>(schema)
            };
            if (config.Service == "openai") format["strict"] = true;
            body["input"] = new[] { new { type = "message", role = "user", content } };
            body["text"] = new { format };
        }
        return JsonContent.Create(body);
    }

    private static string? ChatText(JsonElement response)
    {
        var choices = response.GetProperty("choices");
        if (choices.GetArrayLength() == 0) return null;
        var choice = choices[0];
        switch (choice.GetProperty("finish_reason").GetString())
        {
            case "stop": break;
            case "length": throw new TranslationException("API 未返回完整结果，请缩小选区后重试。", LessonRetry.Truncated);
            case "content_filter": throw new TranslationException("模型拒绝处理这段内容，请更换选区。");
            default: throw new TranslationException("API 未完成请求，请检查模型后重试。");
        }
        var message = choice.GetProperty("message");
        if (message.TryGetProperty("refusal", out var refusal) && !string.IsNullOrEmpty(refusal.GetString()))
            throw new TranslationException("模型拒绝处理这段内容，请更换选区。");
        return message.GetProperty("content").GetString();
    }

    private static string OutputText(JsonElement response)
    {
        switch (response.GetProperty("status").GetString())
        {
            case "completed": break;
            case "incomplete":
                if (response.TryGetProperty("incomplete_details", out var details) && details.ValueKind == JsonValueKind.Object &&
                    details.TryGetProperty("reason", out var reason) && reason.GetString() == "content_filter")
                    throw new TranslationException("模型拒绝处理这段内容，请更换选区。");
                throw new TranslationException("API 未返回完整结果，请缩小选区后重试。", LessonRetry.Truncated);
            default: throw new TranslationException("API 未完成请求，请检查模型后重试。");
        }
        var text = new StringBuilder();
        foreach (var item in response.GetProperty("output").EnumerateArray())
        {
            if (item.GetProperty("type").GetString() != "message") continue;
            foreach (var part in item.GetProperty("content").EnumerateArray())
            {
                switch (part.GetProperty("type").GetString())
                {
                    case "refusal": throw new TranslationException("模型拒绝处理这段内容，请更换选区。");
                    case "output_text": text.Append(part.GetProperty("text").GetString()); break;
                }
            }
        }
        return text.ToString();
    }

    // The service's raw error message can echo sensitive input, including part of the API key.
    private static TranslationException Failure(int status, TimeSpan? retryAfter = null) => new(status switch
    {
        >= 300 and < 400 => "API 请求失败，已阻止重定向，请检查服务地址。",
        400 or 422 => "API 不接受该请求，请检查模型是否支持图片和结构化输出。",
        401 => "API 身份验证失败，请检查密钥。",
        402 => "API 余额不足，请检查账户用量。",
        403 or 404 => "没有权限使用该模型或接口不存在，请检查服务地址、模型名称和访问权限。",
        408 or 504 => $"服务端请求超时（HTTP {status}）。",
        413 => "截图过大，请缩小选区后重试。",
        429 => "API 请求已限流或额度已用完，请检查用量或稍后重试。",
        >= 500 => "API 服务暂时不可用，请稍后重试。",
        _ => "API 请求失败，请检查设置和网络。"
    }, RetryPolicy(status, retryAfter), retryAfter) { Kind = FailureKind.Http, HttpStatus = status == 0 ? null : status };

    private static LessonRetry RetryPolicy(int status, TimeSpan? retryAfter)
    {
        // A 429 without a short server-supplied delay can mean exhausted credit.
        if (retryAfter > TimeSpan.FromSeconds(60)) return LessonRetry.Never;
        if (status is 408 or 504) return LessonRetry.Timeout;
        return status is 500 or 502 or 503 ||
            (status == 429 && retryAfter.HasValue) ? LessonRetry.Transient : LessonRetry.Never;
    }
}
