using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ScreenLingo.Engine;

internal enum Work { Idle, Translating, Explaining }

// All public methods and continuations run on the UI thread. Never trust a cancelled
// engine to stop immediately: every completion must also match the active operation.
internal sealed class ReadingSession(ITranslationEngine engine, Func<TimeSpan, CancellationToken, Task>? delay = null,
    Action<LessonFailure>? diagnose = null)
{
    private ITranslationEngine _engine = engine;
    private ITranslationEngine _currentImageEngine = engine;

    // New background applies to the next capture. Never send either title on later
    // retries or lessons for a screenshot from before the change.
    internal void ChangeBackground(ITranslationEngine next, ITranslationEngine withoutBackground)
    {
        _engine = next;
        _currentImageEngine = withoutBackground;
    }

    public void ChangeEngine(ITranslationEngine next)
    {
        _currentImageEngine = _engine = next;
        Clear();
    }

    private CancellationTokenSource? _active;
    private byte[]? _retryImage;
    private DateTime _imageTime;
    private Stopwatch _timer = new();
    public event Action? Changed;
    internal event Action<string>? SetupNeeded;

    private void ReportSetupProblem(Exception? error)
    {
        if (error is TranslationException { HttpStatus: 401 or 403 or 404 } or TranslationException { Kind: FailureKind.Setup })
            SetupNeeded?.Invoke(error.Message);
    }
    public Work Stage { get; private set; }
    public bool Study { get; private set; }
    // A level change redisplays the cached lesson. Only a new explanation reads this value.
    public bool HasBasics { get; set; }
    public Translation? Result { get; private set; }
    internal long ResultVersion { get; private set; }
    public Lesson? Notes { get; private set; }
    public const int LessonLimit = 1500;
    public const int MaxLessonRetries = 3;
    public const int LessonBatchSize = 3;
    private const int ParallelBatches = 2;
    public int CompletedSentences => Notes?.BySentence?.Count(row => row != null) ?? 0;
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
        if (CanRetryImage) return TranslateImageAsync(_retryImage!, _imageTime, _currentImageEngine);
        if (Stage == Work.Idle && LessonError != null && Study) return ExplainAsync();
        return Task.CompletedTask;
    }

    public Task TranslateAsync(byte[] png, DateTime captured) => TranslateImageAsync(png,captured,_engine);

    private async Task TranslateImageAsync(byte[] png, DateTime captured, ITranslationEngine service)
    {
        Invalidate();
        _currentImageEngine = service;
        using var operation = new CancellationTokenSource();
        _active = operation;
        _retryImage = png;
        _imageTime = captured;
        Error = null;
        Stage = Work.Translating;
        Exception? failure = null;
        _timer.Restart();
        Changed?.Invoke();
        try
        {
            var result = await service.TranslateAsync(png, operation.Token);
            if (_active != operation) return;
            Result = result;
            ResultVersion++;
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
            failure = ex;
        }
        if (_active != operation) return;
        Stage = Work.Idle;
        _active = null;
        if (Study && Error == null) await ExplainAsync();
        else
        {
            Changed?.Invoke();
            ReportSetupProblem(failure);
        }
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
        Exception? failure = null;
        SentenceIndex = index;
        SentenceError = null;
        LessonError = null;
        _timer.Restart();
        var pairs = Result.Sentences;
        // Retain original row positions. A subset request uses its own consecutive IDs.
        int[] missing = index.HasValue ? [index.Value] : pairs == null ? [0] :
            Enumerable.Range(0, pairs.Length).Where(i => Notes?.BySentence?[i] == null).ToArray();
        bool level = HasBasics;
        var initial = new Queue<int[]>(missing.Chunk(LessonBatchSize));
        var pending = new List<Task<BatchResult>>();
        var recovery = new Queue<(int[] Rows, TranslationException Error)>();
        int retries = 0;
        TimeSpan cooldown = TimeSpan.Zero;
        Changed?.Invoke();
        try
        {
            // Only this loop mutates session state. Responses may arrive in any order.
            while (_active == operation && (initial.Count + pending.Count + recovery.Count > 0))
            {
                // A service cooldown applies to all subsequent calls. Still publish in-flight results.
                if (cooldown > TimeSpan.Zero && pending.Count == 0 && initial.Count > 0)
                {
                    RetryStatus = "服务要求稍后继续，正在等待…";
                    Changed?.Invoke();
                    await (delay ?? Task.Delay)(cooldown, operation.Token);
                    if (_active != operation) return;
                    cooldown = TimeSpan.Zero;
                    RetryStatus = RetryReason = null;
                    Changed?.Invoke();
                }
                while (cooldown == TimeSpan.Zero && pending.Count < ParallelBatches && initial.TryDequeue(out var batch))
                    pending.Add(Fetch(batch));

                // Finish initial work before spending the shared recovery budget.
                if (pending.Count == 0)
                {
                    var (rows, reason) = recovery.Dequeue();
                    if (retries >= MaxLessonRetries)
                    {
                        int remaining = pairs == null ? 1 : pairs.Length - CompletedSentences;
                        throw new TranslationException($"已重试 {retries} 次，" +
                            (pairs != null && index == null ? $"仍有 {remaining} 句未完成。" : "讲解仍未完成。") + reason.Message);
                    }
                    var pause = TimeSpan.FromSeconds(1 << retries);
                    if (cooldown > pause) pause = cooldown;
                    cooldown = TimeSpan.Zero;
                    string scope = pairs == null ? "" : $"第 {string.Join("、", rows.Select(i => i+1))} 句";
                    RetryReason = reason.Message;
                    RetryStatus = $"正在重试{scope}讲解  ·  {++retries}/{MaxLessonRetries}";
                    Changed?.Invoke();
                    await (delay ?? Task.Delay)(pause, operation.Token);
                    if (_active != operation) return;
                    pending.Add(Fetch(rows));
                }

                var completed = await Task.WhenAny(pending).WaitAsync(operation.Token);
                pending.Remove(completed);
                if (_active != operation) return;
                var response = await completed;
                var failed = response.Rows;
                var error = response.Error;
                if (response.Value is { } lesson)
                {
                    if (pairs == null) { Notes = lesson; break; }
                    var merged = Notes?.BySentence is { } cached ? (Lesson?[])cached.Clone() : new Lesson?[pairs.Length];
                    if (failed.Length == 1 && lesson.BySentence == null)
                        merged[failed[0]] = lesson;
                    else if (lesson.BySentence is { } returned && returned.Length == failed.Length)
                        for (int j = 0; j < failed.Length; j++) merged[failed[j]] = returned[j];
                    else error = new TranslationException("讲解句数与请求不符。", LessonRetry.Transient) { Kind = FailureKind.InvalidResponse };
                    Notes = Lesson.ForParagraph(merged);
                    failed = failed.Where(i => merged[i] == null).ToArray();
                    if (failed.Length > 0)
                        error ??= new TranslationException("部分讲解缺失或与原文不符。", LessonRetry.Transient) { Kind = FailureKind.Partial };
                }
                if (error != null)
                {
                    var kind = error.Retry == LessonRetry.Truncated ? FailureKind.Truncated : error.Kind;
                    diagnose?.Invoke(new LessonFailure(kind, error.HttpStatus, failed.Select(i => i+1).ToArray(),
                        retries, response.ElapsedMs));
                    if (error.Retry == LessonRetry.Never) throw error;
                    int size = error.Retry is LessonRetry.Timeout or LessonRetry.Truncated ? (failed.Length+1)/2 : failed.Length;
                    foreach (var subset in failed.Chunk(size)) recovery.Enqueue((subset,error));
                    if (error.RetryAfter is { } minimum && minimum > cooldown)
                    {
                        cooldown = minimum;
                        RetryReason = error.Message;
                    }
                }
                if (_active != operation) return;
                if (pending.Count + initial.Count + recovery.Count > 0) Changed?.Invoke();
            }
            if (_active != operation) return;
            SentenceIndex = null;
            LessonTime = _timer.Elapsed;
        }
        catch (Exception ex)
        {
            if (_active != operation) return;
            operation.Cancel();
            if (index != null) SentenceError = UserMessage(ex);
            else LessonError = UserMessage(ex);
            failure = ex;
        }
        if (_active != operation) return;
        _active = null;
        RetryStatus = RetryReason = null;
        Stage = Work.Idle;
        Changed?.Invoke();
        ReportSetupProblem(failure);

        async Task<BatchResult> Fetch(int[] rows)
        {
            var started = Stopwatch.StartNew();
            try
            {
                var request = pairs == null || rows.Length == pairs.Length ? input :
                    Translation.Group(rows.Select(i => pairs[i]).ToArray());
                var value = await _currentImageEngine.ExplainAsync(request, operation.Token, level);
                return new(rows, value, null, started.ElapsedMilliseconds);
            }
            catch (Exception ex)
            {
                return new(rows, null, ex as TranslationException ?? new TranslationException(UserMessage(ex)), started.ElapsedMilliseconds);
            }
        }
    }

    private sealed record BatchResult(int[] Rows, Lesson? Value, TranslationException? Error, long ElapsedMs);

    private static string UserMessage(Exception ex) => ex is TranslationException
        ? ex.Message : "未能完成请求，请检查翻译服务设置和网络连接。";
}
