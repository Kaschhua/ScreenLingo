using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ScreenLingo.Engine;

namespace ScreenLingo.Checks;

internal static partial class ApiChecks
{
    private static async Task CheckLessonRetries(ApiProfile deepSeek)
    {
        var pairs = ModelOutput.ParseTranslation(Program.PairsJson).Sentences!;
        using var notes = JsonDocument.Parse(Program.NotesJson);
        var rows = notes.RootElement.GetProperty("lessons");
        string third = rows[0].GetRawText();
        string firstTwo = JsonSerializer.Serialize(new { lessons = new[] { rows[1], rows[2] } });
        foreach (bool chat in new[] { false, true })
        {
            var profile = deepSeek with { Protocol = chat ? "chat" : "responses" };
            HttpResponseMessage Reply(string text) => chat ?
                Response(JsonSerializer.Serialize(new { choices = new[] { new { finish_reason = "stop", message = new { content = text } } } })) :
                Response(JsonSerializer.Serialize(new { status = "completed",
                    output = new[] { new { type = "message", content = new[] { new { type = "output_text", text } } } } }));

            var pauses = new List<double>();
            var requests = new List<string>();
            int images = 0;
            Func<int,HttpResponseMessage> answer = _ => Reply(Program.NotesJson);
            var handler = new Handler(async (request, ct) =>
            {
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                var content = body.RootElement.GetProperty(chat ? "messages" : "input")[0].GetProperty("content");
                if (content.ValueKind == JsonValueKind.Array && content.GetArrayLength() == 2)
                {
                    images++;
                    return Reply(Program.PairsJson);
                }
                string prompt = chat ? content.GetString()! : content[0].GetProperty("text").GetString()!;
                requests.Add(prompt[(prompt.LastIndexOf('\n')+1)..]);
                return answer(requests.Count);
            });
            using var client = new HttpClient(handler);
            var failures = new List<LessonFailure>();
            var session = new ReadingSession(new ApiEngine(profile, Dummy, client), (duration, _) =>
            {
                pauses.Add(duration.TotalSeconds);
                return Task.CompletedTask;
            },failures.Add);
            await session.SwitchAsync(true);
            async Task Run(Func<int,HttpResponseMessage> response)
            {
                pauses.Clear();
                requests.Clear();
                int before = images;
                answer = response;
                await session.TranslateAsync(Image, DateTime.Now);
                Check(images == before + 1 && session.Result?.Sentences?.Length == 3 && session.RetryStatus == null &&
                    session.Stage == Work.Idle, "自动重试不重发图片，结束后清除进度");
            }
            bool Complete() => session.LessonError == null && session.Notes?.BySentence is [not null, not null, not null];
            bool OnlyThird(string payload) => JsonSerializer.Deserialize<Translation>(payload, JsonSerializerOptions.Web) == pairs[2];

            await Run(n => n == 1 ? Reply(firstTwo) : Reply(third));
            Check(Complete() && requests.Count == 2 && OnlyThird(requests[1]), "仅补缺失的第三句");
            await Run(n => n switch
            {
                1 => Response("",503),
                2 => Reply("{"),
                3 => Reply(firstTwo),
                _ => Reply(third)
            });
            Check(Complete() && pauses.SequenceEqual([1d,2d,4d]) && requests.Count == 4 &&
                OnlyThird(requests[3]), "网络、格式及部分恢复共用三次预算");

            await Run(n => n == 1 ? Reply(firstTwo) : Response("",408));
            Check(requests.Count == 4 && requests.Skip(1).All(OnlyThird) && session.LessonError!.Contains("已重试 3 次") &&
                session.Notes?.BySentence is [not null,not null,null], "超时停止，保留成功项");
            await session.SwitchAsync(false);
            await session.SwitchAsync(true);
            Check(requests.Count == 4, "切换模式不重置上限");
            int imageCount = images;
            answer = _ => Reply(third);
            await session.RetryAsync();
            Check(Complete() && requests.Count == 5 && OnlyThird(requests.Last()) && images == imageCount, "手动只重试缺失项");

            await Run(n => n switch
            {
                1 => Response(chat ? """{"choices":[{"finish_reason":"length"}]}""" : """{"status":"incomplete"}"""),
                2 => Reply(firstTwo),
                _ => Reply(third)
            });
            Check(Complete() && requests.Count == 3 && requests[1].Contains(pairs[0].Source) &&
                !requests[1].Contains(pairs[2].Source) && OnlyThird(requests[2]), "截断后拆分");
            foreach (int status in new[] {408,504})
            {
                await Run(n => n == 1 ? Response("",status) : Reply(n == 2 ? firstTwo : third));
                Check(Complete() && requests.Count == 3 && !requests[1].Contains(pairs[2].Source) &&
                    OnlyThird(requests[2]) && failures.Last().HttpStatus == status &&
                    failures.Last().Sentences.SequenceEqual([1,2,3]), "超时拆分并记录来源");
            }
            await Run(_ => Response("",504));
            Check(requests.Count == 4 && session.LessonError!.Contains("已重试 3 次"), "超时拆分共享总预算");
            await Run(n =>
            {
                if (n > 1) return Reply(Program.NotesJson);
                var limited = Response("",429);
                limited.Headers.RetryAfter = new(TimeSpan.FromSeconds(8));
                return limited;
            });
            Check(Complete() && pauses.SequenceEqual([8d]), "尊重服务端等待时间");

            foreach (int code in new[] { 400, 401, 402, 403, 413, 429 })
            {
                await Run(_ => Response("",code));
                Check(requests.Count == 1 && pauses.Count == 0 && session.LessonError != null, "不重试 " + code);
            }
            await Run(_ => Response(chat ? """{"choices":[{"finish_reason":"content_filter"}]}""" :
                """{"status":"incomplete","incomplete_details":{"reason":"content_filter"}}"""));
            Check(requests.Count == 1 && session.LessonError!.Contains("拒绝"), "拒绝处理立即停止");
        }
        Console.WriteLine("PASS lesson HTTP retry limits, partial requests, split, manual recovery, Retry-After and terminal errors");
    }
}

internal static partial class Program
{
    private static async Task CheckRetryCancellation()
    {
        var engine = new FakeEngine { Explain = () => throw new TranslationException("临时故障", LessonRetry.Transient) };
        var s = new ReadingSession(engine, (_, token) => Task.Delay(Timeout.Infinite, token));
        await s.SwitchAsync(true);
        var retry = s.TranslateAsync([1], DateTime.Now);
        Assert(s.RetryStatus!.Contains("1/3") && s.Result == Sample, "single retry status");
        s.Cancel();
        await retry.WaitAsync(TimeSpan.FromSeconds(1));
        Assert(s.RetryStatus == null && s.LessonError!.Contains("取消") && engine.Explanations == 1, "cancel backoff");
        retry = s.TranslateAsync([2], DateTime.Now);
        engine.Explain = () => Task.FromResult(Details);
        await s.TranslateAsync([3], DateTime.Now);
        await retry.WaitAsync(TimeSpan.FromSeconds(1));
        Assert(s.Notes == Details && s.LessonError == null && engine.Explanations == 3, "stale retry after new translation");

        var result = ModelOutput.ParseTranslation(PairsJson);
        var valid = ModelOutput.ParseLesson(NotesJson, result).BySentence!;
        var fake = new FakeEngine { Translate = () => Task.FromResult(result) };
        fake.Explain = () => Task.FromResult(fake.Explanations switch
        {
            1 => Lesson.ForParagraph([null,valid[1],null]),
            2 => Lesson.ForParagraph([null,valid[2]]),
            _ => valid[0]!
        });
        var subset = new ReadingSession(fake, (_,_) => Task.CompletedTask);
        await subset.SwitchAsync(true);
        await subset.TranslateAsync([1], DateTime.Now);
        Assert(subset.Notes!.BySentence!.SequenceEqual(valid) && fake.LastInput == result.Sentences![0] &&
            fake.Explanations == 3, "remap non-contiguous failed sentences");
        Console.WriteLine("PASS retry cancellation, new result and non-contiguous sentence recovery");
    }
}
