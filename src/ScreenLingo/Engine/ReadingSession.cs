using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ScreenLingo.Engine;

internal enum Work { Idle, Translating, Explaining }

// All public methods and continuations run on the UI thread. Never trust a cancelled
// engine to stop immediately: every completion must also match the active operation.
internal sealed class ReadingSession(ITranslationEngine engine, Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    private ITranslationEngine _engine = engine;

    public void ChangeEngine(ITranslationEngine next)
    {
        _engine = next;
        Clear();
    }

    private CancellationTokenSource? _active;
    private byte[]? _retryImage;
    private DateTime _imageTime;
    private Stopwatch _timer = new();
    public event Action? Changed;
    public Work Stage { get; private set; }
    public bool Study { get; private set; }
    // A level change redisplays the cached lesson. Only a new explanation reads this value.
    public bool HasBasics { get; set; }
    public Translation? Result { get; private set; }
    public Lesson? Notes { get; private set; }
    public const int LessonLimit = 1500;
    public const int MaxLessonRetries = 3;
    public string? RetryStatus { get; private set; }
    public string? RetryReason { get; private set; }
    public int? SentenceIndex { get; private set; }
    public string? SentenceError { get; private set; }
    public string? Error { get; private set; }
    public string? LessonError { get; private set; }
    public bool CanRetryImage => _retryImage is not null && Stage == Work.Idle;
    public TimeSpan Elapsed => _timer.Elapsed;
    public TimeSpan TranslationTime { get; private set; }
    public TimeSpan LessonTime { get; private set; }
    public DateTime ResultTime { get; private set; }

    private void Invalidate()
    {
        var pending = _active;
        _active = null;
        Stage = Work.Idle;
        RetryStatus = RetryReason = null;
        pending?.Cancel();
    }

    public void Clear()
    {
        Invalidate();
        _retryImage = null;
        Result = null;
        Notes = null;
        SentenceIndex = null;
        SentenceError = null;
        Error = LessonError = null;
        Changed?.Invoke();
    }

    public void Cancel()
    {
        var stage = Stage;
        Invalidate();
        if (stage == Work.Explaining && SentenceIndex != null)
            SentenceError = "已取消本句讲解。";
        else if (stage == Work.Explaining)
            LessonError = "已取消讲解，译文仍可查看。";
        if (stage == Work.Translating)
            Error = "已取消翻译。";
        Changed?.Invoke();
    }

    public Task SwitchAsync(bool study)
    {
        Study = study;
        if (study && Stage == Work.Idle && Result != null && Notes == null && Error == null && LessonError == null)
            return ExplainAsync();
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    public Task RetryAsync()
    {
        if (CanRetryImage) return TranslateAsync(_retryImage!, _imageTime);
        if (Stage == Work.Idle && LessonError != null && Study) return ExplainAsync();
        return Task.CompletedTask;
    }

    public async Task TranslateAsync(byte[] png, DateTime captured)
    {
        Invalidate();
        using var operation = new CancellationTokenSource();
        _active = operation;
        _retryImage = png;
        _imageTime = captured;
        Error = null;
        Stage = Work.Translating;
        _timer.Restart();
        Changed?.Invoke();
        try
        {
            var result = await _engine.TranslateAsync(png, operation.Token);
            if (_active != operation) return;
            Result = result;
            ResultTime = captured;
            TranslationTime = _timer.Elapsed;
            LessonTime = TimeSpan.Zero;
            Notes = null;
            SentenceIndex = null;
            SentenceError = null;
            LessonError = null;
            _retryImage = null;
        }
        catch (Exception ex)
        {
            if (_active != operation) return;
            Error = UserMessage(ex);
        }
        if (_active != operation) return;
        Stage = Work.Idle;
        _active = null;
        if (Study && Error == null) await ExplainAsync();
        else Changed?.Invoke();
    }

    public Task ExplainSentenceAsync(int index)
    {
        if (Stage != Work.Idle || !Study || Result?.Sentences is not { } pairs ||
            Notes?.BySentence is not { } available || index < 0 || index >= pairs.Length ||
            available[index] != null || pairs[index].Source.Length > LessonLimit)
            return Task.CompletedTask;
        return ExplainAsync(index);
    }

    private async Task ExplainAsync(int? index = null)
    {
        if (Result == null) return;
        var input = index.HasValue ? Result.Sentences![index.Value] : Result;
        if (input.Source.Length > LessonLimit)
        {
            if (input.Sentences is { } longParagraph)
                Notes = Lesson.ForParagraph(new Lesson?[longParagraph.Length]);
            else
                LessonError = "本次原文超过 1500 字符，请缩小选区后再学习。";
            Changed?.Invoke();
            return;
        }
        using var operation = new CancellationTokenSource();
        _active = operation;
        Stage = Work.Explaining;
        SentenceIndex = index;
        SentenceError = null;
        LessonError = null;
        _timer.Restart();
        var pairs = Result.Sentences;
        // Retain original row positions. A subset request uses its own consecutive IDs.
        int[] missing = index.HasValue ? [index.Value] : pairs == null ? [0] :
            Enumerable.Range(0, pairs.Length).Where(i => Notes?.BySentence?[i] == null).ToArray();
        int batchSize = missing.Length;
        bool level = HasBasics;
        int retries = 0;
        Changed?.Invoke();
        try
        {
            while (missing.Length > 0 && _active == operation)
            {
                var batch = missing.Take(batchSize).ToArray();
                var request = pairs == null || batch.Length == pairs.Length ? input :
                    Translation.Group(batch.Select(i => pairs[i]).ToArray());
                TimeSpan? retryAfter = null;
                try
                {
                    var lesson = await _engine.ExplainAsync(request, operation.Token, level);
                    if (_active != operation) return;
                    if (pairs == null)
                    {
                        Notes = lesson;
                        break;
                    }
                    var rows = Notes?.BySentence is { } previous ? (Lesson?[])previous.Clone() : new Lesson?[pairs.Length];
                    if (batch.Length == 1 && lesson.BySentence == null)
                        rows[batch[0]] = lesson;
                    else if (lesson.BySentence is { } returned && returned.Length == batch.Length)
                        for (int j = 0; j < batch.Length; j++) rows[batch[j]] = returned[j];
                    else
                        throw new TranslationException("讲解句数与请求不符。", LessonRetry.Transient);
                    Notes = Lesson.ForParagraph(rows);
                    missing = missing.Where(i => rows[i] == null).ToArray();
                    if (missing.Length == 0) break;
                    RetryReason = batch.Any(i => rows[i] == null) ? "部分讲解缺失或与原文不符。" : null;
                }
                catch (TranslationException ex) when (ex.Retry != LessonRetry.Never)
                {
                    if (_active != operation) return;
                    RetryReason = ex.Message;
                    retryAfter = ex.RetryAfter;
                    if (ex.Retry == LessonRetry.Truncated)
                        batchSize = Math.Max(1, (batch.Length + 1) / 2);
                }

                // The entire operation shares one budget, including split batches and partial results.
                if (retries >= MaxLessonRetries)
                    throw new TranslationException($"已重试 {retries} 次，" +
                        (pairs != null && index == null ? $"仍有 {missing.Length} 句未完成。" : "讲解仍未完成。") +
                        RetryReason);
                var pause = TimeSpan.FromSeconds(1 << retries);
                if (retryAfter is { } minimum && minimum > pause) pause = minimum;
                retries++;
                string scope = pairs == null ? "讲解" : missing.Length == 1 ? $"第 {missing[0]+1} 句讲解" :
                    $"剩余 {missing.Length} 句讲解";
                RetryStatus = $"正在重试{scope}  ·  {retries}/{MaxLessonRetries}";
                Changed?.Invoke();
                await (delay ?? Task.Delay)(pause, operation.Token);
            }
            if (_active != operation) return;
            SentenceIndex = null;
            LessonTime = _timer.Elapsed;
        }
        catch (Exception ex)
        {
            if (_active != operation) return;
            if (index != null) SentenceError = UserMessage(ex);
            else LessonError = UserMessage(ex);
        }
        if (_active != operation) return;
        _active = null;
        RetryStatus = RetryReason = null;
        Stage = Work.Idle;
        Changed?.Invoke();
    }

    private static string UserMessage(Exception ex) => ex is TranslationException
        ? ex.Message : "未能完成请求，请检查翻译服务设置和网络连接。";
}
