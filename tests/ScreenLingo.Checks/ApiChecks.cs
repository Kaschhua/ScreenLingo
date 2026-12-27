using System;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ScreenLingo.Engine;

namespace ScreenLingo.Checks;

internal static partial class ApiChecks
{
    private const string Dummy = "sk-offline-test-only";
    private static readonly byte[] Image = [137, 80, 78, 71];
    private static readonly Translation Sample = new("雨です。", "下雨了。", "ja");

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            return respond(request, token);
        }
    }

    private static void Check(bool pass, string label)
    {
        if (!pass) throw new InvalidOperationException("API 离线测试未通过：" + label);
    }

    private static HttpResponseMessage Response(string body, int code = 200) =>
        new((HttpStatusCode)code) { Content = new StringContent(body) };

    private static async Task ExpectError(Func<Task> run, string expected)
    {
        try { await run(); }
        catch (TranslationException ex)
        {
            Check(ex.Message.Contains(expected) && !ex.ToString().Contains(Dummy), expected);
            return;
        }
        throw new InvalidOperationException("未检测到预期 API 错误：" + expected);
    }

    internal static HttpClient SampleClient(byte[] sampleImage, bool wrong=false) => new(new Handler(async (request, ct) =>
    {
        if (request.Method==HttpMethod.Get)
        {
            Check(request.RequestUri?.AbsoluteUri=="https://api.deepseek.com/models"
                && request.Headers.Authorization?.Parameter=="settings-test" && request.Content==null,"models endpoint");
            return Response("""{"data":[{"id":"deepseek-flash"},{"id":"deepseek-flash"},{"id":"sk-invalid"},{}]}""");
        }
        Check(request.RequestUri?.AbsoluteUri == "https://api.deepseek.com/responses"
            && request.Headers.Authorization?.Parameter == "settings-test", "设置页发送目标");
        using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
        var root = json.RootElement;
        Check(root.GetProperty("model").GetString() == "deepseek-flash" &&
            root.GetProperty("input")[0].GetProperty("content")[1].GetProperty("image_url").GetString() ==
                "data:image/png;base64," + Convert.ToBase64String(sampleImage), "设置页内置样例图");
        var text = """{"sentences":[{"source":"晴れの日は3267円。","zh":"晴天时为3267日元。","lang":"ja"}]}""";
        if (wrong) text=text.Replace("3267","1111");
        return Response(JsonSerializer.Serialize(new
        {
            status = "completed",
            output = new[] { new { type = "message", content = new[] { new { type = "output_text", text } } } }
        }));
    }));

    private static async Task RoundTrip(ApiProfile profile, bool paragraph)
    {
        bool chat = profile.Protocol == "chat" || profile.Protocol=="auto" && profile.BaseUrl.Contains("gateway.example.org");
        bool openAi = profile.BaseUrl=="https://api.openai.com/v1";
        string prefix=ModelOutput.BackgroundPrefix(new("云海来信\n备注：雨\n伞",profile.Protocol=="auto"));
        string endpoint = profile.BaseUrl + (chat ? "/chat/completions" : "/responses");
        int calls = 0;
        var handler = new Handler(async (request, ct) =>
        {
            bool image = ++calls == 1;
            Check(request.Method == HttpMethod.Post && request.RequestUri?.AbsoluteUri == endpoint
                && request.Headers.Authorization?.ToString() == "Bearer " + Dummy, "地址和授权头");
            string body = await request.Content!.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            Check(root.GetProperty("model").GetString() == profile.Model && (!openAi || !root.GetProperty("store").GetBoolean())
                && !body.Contains(Dummy) && !root.TryGetProperty("tools", out _) &&
                !root.TryGetProperty("previous_response_id", out _), "独立请求");
            if (image && profile.BaseUrl=="https://api.deepseek.com")
                Check(chat ? root.GetProperty("thinking").GetProperty("type").GetString() == "disabled"
                    : root.GetProperty("reasoning").GetProperty("effort").GetString() == "none", "DeepSeek 图片翻译关闭深度思考");
            else
                Check(!root.TryGetProperty("thinking", out _) && !root.TryGetProperty("reasoning", out _), "不覆盖其他模型思考配置");
            string schema = image ? ModelOutput.TranslationSchema : paragraph ? ModelOutput.ParagraphSchema : ModelOutput.LessonSchema;
            var input = root.GetProperty(chat ? "messages" : "input");
            var parts = input[0].GetProperty("content");
            Check(input.GetArrayLength() == 1 && input[0].GetProperty("role").GetString() == "user", "单次输入");
            string prompt = chat && !image ? parts.GetString()! : parts[0].GetProperty("text").GetString()!;
            if (chat)
            {
                Check(root.GetProperty("response_format").GetProperty("type").GetString() == "json_object" &&
                    prompt.Contains(schema) && prompt.Contains("JSON"), "Chat 结构说明");
            }
            else
            {
                var format = root.GetProperty("text").GetProperty("format");
                Check(format.GetProperty("type").GetString() == "json_schema" &&
                    format.GetProperty("name").GetString() == (image ? "translation" : "lesson") &&
                    (openAi ? format.GetProperty("strict").GetBoolean() : !format.TryGetProperty("strict", out _)) &&
                    JsonElement.DeepEquals(format.GetProperty("schema"), JsonSerializer.Deserialize<JsonElement>(schema)),
                    "Responses 结构化输出");
            }
            string text;
            Check(prompt.Contains("云海来信")== (profile.Protocol=="auto") &&
                (prefix=="" || prompt.Contains(prefix)), "API background matches both requests");
            if (image)
            {
                var url = parts[1].GetProperty("image_url");
                Check(parts.GetArrayLength() == 2 && prompt.Contains(ModelOutput.PromptFor("ja")) &&
                    parts[0].GetProperty("type").GetString() == (chat ? "text" : "input_text") &&
                    parts[1].GetProperty("type").GetString() == (chat ? "image_url" : "input_image") &&
                    (chat ? url.GetProperty("url") : url).GetString() == "data:image/png;base64," + Convert.ToBase64String(Image),
                    "翻译图片和语言提示");
                text = paragraph ? Program.PairsJson :
                    JsonSerializer.Serialize(new { sentences = new[] { Sample } }, JsonSerializerOptions.Web);
            }
            else if (paragraph)
            {
                var instructions = ModelOutput.LessonPromptFor(false);
                int start = prompt.IndexOf(instructions, StringComparison.Ordinal);
                using var material = JsonDocument.Parse(prompt[(prompt.LastIndexOf('\n') + 1)..]);
                var pairs = material.RootElement.GetProperty("sentences");
                Check(start >= 0 && !body.Contains("image_url") && pairs.GetArrayLength() == 3 &&
                    pairs[1].GetProperty("id").GetInt32() == 2 &&
                    pairs[1].GetProperty("source").GetString() == "傘を持っていきましょう。", "段落只提交有序文本");
                text = Program.NotesJson;
            }
            else
            {
                string instructions = ModelOutput.LessonPromptFor(calls == 3);
                int start = prompt.IndexOf(instructions, StringComparison.Ordinal);
                Check((chat || parts.GetArrayLength() == 1) && !body.Contains("image_url") && !body.Contains("data:image") &&
                    start >= 0 && JsonSerializer.Deserialize<Translation>(
                        prompt[(start + instructions.Length)..], JsonSerializerOptions.Web) == Sample,
                    "按学习水平讲解且仅包含本次文本");
                text = """
                    {"segments":[{"text":"雨","reading":"あめ"},{"text":"です。","reading":""}],
                     "words":[{"surface":"雨","lemma":"雨","reading":"あめ","pos":"名词","meaning":"雨","level":"basic"}],
                     "grammar":[{"quote":"雨です","pattern":"名词＋です","note":"礼貌地陈述情况。",
                                 "example":"明日は休みです。","exampleZh":"明天休息。","level":"focus"}]}
                    """;
            }
            if (chat) return Response(JsonSerializer.Serialize(new
            {
                choices = new[] { new { finish_reason = "stop", message = new { content = text, reasoning_content = "ignore" } } }
            }));
            return Response(JsonSerializer.Serialize(new
            {
                status = "completed",
                output = new object[] { new { type = "reasoning" },
                    new { type = "message", content = new[] { new { type = "output_text", text } } } }
            }));
        });
        using var http = new HttpClient(handler);
        var engine = new ApiEngine(profile with { Model = " " + profile.Model + " " }, Dummy, http, "ja",prefix);
        var result = await engine.TranslateAsync(Image, default);
        var lesson = await engine.ExplainAsync(result, default);
        if (paragraph)
        {
            Check(handler.Calls == 2 && lesson.BySentence is [not null, not null, not null] &&
                lesson.BySentence[1]!.Grammar[0].Quote == "持っていき", "段落一次翻译一次讲解");
            return;
        }
        var advanced = await engine.ExplainAsync(result, default, hasBasics: true);
        Check(result == Sample && handler.Calls == 3, "翻译一次，分别讲解");
        foreach (var item in new[] { lesson, advanced })
            Check(item.Segments[0].Reading == "あめ" && item.Words[0].Level == "basic" &&
                item.Grammar[0] is { Example: "明日は休みです。", ExampleZh: "明天休息。", Level: "focus" },
                "两档均保留例句和基础项");
    }

    private static async Task CheckCredentialPrivacy(ApiProfile profile)
    {
        string marker = Guid.NewGuid().ToString("N");
        bool escaped = false;
        var handler = new Handler((request,_) =>
        {
            string payload = JsonSerializer.Serialize(new { source="Hello", zh="你好 " + marker, lang="en" });
            if (escaped) payload = payload.Replace(marker, $"\\u{(int)marker[0]:X4}" + marker[1..]);
            var body = request.Method == HttpMethod.Get
                ? JsonSerializer.Serialize(new { data = new[] { new { id = "vision" }, new { id = "vision-" + marker } } })
                : JsonSerializer.Serialize(new { choices = new[] { new { finish_reason="stop", message=new { content=payload } } } });
            return Task.FromResult(Response(body));
        });
        using var http = new HttpClient(handler);
        foreach (var bad in new[] { profile with { Model="model-" + marker }, profile with { Name="名称：" + marker },
            profile with { BaseUrl = profile.BaseUrl + "/" + marker } })
        {
            try { await new ApiEngine(bad,marker,http).TranslateAsync(Image,default); throw new InvalidOperationException("accepted credential in metadata"); }
            catch (TranslationException ex) { Check(!ex.Message.Contains(marker) && handler.Calls==0,"密钥不得写入配置明文字段"); }
        }
        var models = await ApiEngine.ModelsAsync(profile,marker,http,default);
        Check(models is ["vision"],"模型列表过滤密钥回显");
        foreach (bool escape in new[] { false, true })
        {
            escaped = escape;
            try { await new ApiEngine(profile,marker,http).TranslateAsync(Image,default); throw new InvalidOperationException("credential echo"); }
            catch (TranslationException ex) { Check(!ex.Message.Contains(marker) && ex.Message.Contains("密钥") && ex.Retry == LessonRetry.Never,"译文回显"); }
        }
        Console.WriteLine("PASS profile fields and API key echo suppression");
    }

    public static async Task RunAsync()
    {
        Check(!ApiProfile.IsValidModel(Dummy) && !ApiProfile.IsValidModel("https://example.org") &&
            !ApiCredential.IsValidKey("bad\nkey") && !ApiCredential.IsValidKey(new string('x', 1281)), "设置校验");
        var openAi = new ApiProfile("openai", "https://api.openai.com/v1", "gpt-4.1-mini", "responses");
        var deepSeek = new ApiProfile("deepseek", "https://api.deepseek.com", "deepseek-flash", "chat");
        var custom = new ApiProfile("custom", "https://gateway.example.org/compat/v1", "vendor/vision", "chat");
        await CheckCredentialPrivacy(custom);
        await CheckLessonRetries(deepSeek);
        foreach (var api in new[]{openAi,deepSeek,custom})
            await RoundTrip(api with {Provider=Guid.NewGuid().ToString("N"),Protocol="auto"},true);
        foreach (var status in new[]{200,302,401,404})
        {
            var handler=new Handler((_,_)=>Task.FromResult(Response(Dummy,status)));
            using var http=new HttpClient(handler);
            try { await ApiEngine.ModelsAsync(custom,Dummy,http,default); throw new InvalidOperationException("unexpected models"); }
            catch (TranslationException ex) { Check(!ex.Message.Contains(Dummy) && handler.Calls==1,"模型列表错误脱敏"); }
        }
        using (var cancelled=new CancellationTokenSource())
        using (var http=new HttpClient(new Handler(async (_,ct)=>
        {
            cancelled.Cancel();
            await Task.Delay(100,ct);
            return Response("{}");
        })))
        {
            try { await ApiEngine.ModelsAsync(custom,Dummy,http,cancelled.Token); throw new InvalidOperationException("models cancellation"); }
            catch (OperationCanceledException) when (cancelled.IsCancellationRequested) { }
        }
        foreach (var profile in new[] { openAi, deepSeek, custom })
            foreach (var protocol in new[] { "responses", "chat" })
            {
                await RoundTrip(profile with { Protocol = protocol }, false);
                await RoundTrip(profile with { Protocol = protocol }, true);
            }

        foreach (var (code, body, error) in new[]
        {
            (301, Dummy, "重定向"), (400, Dummy, "结构化输出"), (401, Dummy, "身份验证"), (402, Dummy, "余额"),
            (403, Dummy, "权限"), (429, Dummy, "限流"), (503, Dummy, "暂时不可用"),
            (200, Dummy, "格式异常"), (200, """{"status":"incomplete"}""", "完整"),
            (200, """{"status":"completed","output":[]}""", "没有返回文本"),
            (200, """{"status":"completed","output":[{"type":"message","content":[{"type":"refusal"}]}]}""", "拒绝"),
            (200, """{"status":"completed","output":[{"type":"message","content":[{"type":"output_text","text":"{}"}]}]}""", "格式异常")
        })
        {
            var fake = new Handler((_, _) => Task.FromResult(Response(body, code)));
            using var test = new HttpClient(fake);
            await ExpectError(() => new ApiEngine(openAi, Dummy, test).TranslateAsync(Image, default), error);
            Check(fake.Calls == 1, "不重试");
        }
        foreach (var (body, error) in new[]
        {
            ("""{"error":{"message":"sk-offline-test-only"}}""", "请求失败"),
            ("""{"choices":[]}""", "没有返回文本"),
            ("""{"choices":[{"finish_reason":"stop","message":{"content":"   "}}]}""", "没有返回文本"),
            ("""{"choices":[{"finish_reason":"stop","message":{"refusal":"sk-offline-test-only"}}]}""", "拒绝"),
            ("""{"choices":[{"finish_reason":"length"}]}""", "完整"),
            ("""{"choices":[{"finish_reason":"content_filter"}]}""", "拒绝"),
            ("""{"choices":[{"finish_reason":"tool_calls"}]}""", "未完成"),
            ("""{"choices":[{"finish_reason":"stop","message":{"content":"bad"}}]}""", "格式异常")
        })
        {
            var fake = new Handler((_, _) => Task.FromResult(Response(body)));
            using var test = new HttpClient(fake);
            await ExpectError(() => new ApiEngine(deepSeek, Dummy, test).TranslateAsync(Image, default), error);
            Check(fake.Calls == 1, "Chat 不重试");
        }
        using var offline = new HttpClient(new Handler((_, _) => throw new HttpRequestException(Dummy)));
        await ExpectError(() => new ApiEngine(custom, Dummy, offline).TranslateAsync(Image, default), "网络");
        await ExpectError(() => new ApiEngine(custom, "", offline).TranslateAsync(Image, default), "密钥");

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = new Handler(async (_, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return Response("");
        });
        using var blocked = new HttpClient(slow) { Timeout = TimeSpan.FromSeconds(5) };
        using var cancel = new CancellationTokenSource();
        var pending = new ApiEngine(openAi, Dummy, blocked).TranslateAsync(Image, cancel.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        cancel.Cancel();
        try { await pending; throw new InvalidOperationException("API 请求未取消"); }
        catch (OperationCanceledException ex) when (ex.CancellationToken == cancel.Token) { }
        using var timed = new HttpClient(slow, disposeHandler: false) { Timeout = TimeSpan.FromMilliseconds(50) };
        await ExpectError(() => new ApiEngine(deepSeek, Dummy, timed).TranslateAsync(Image, default), "超时");
    }
}
