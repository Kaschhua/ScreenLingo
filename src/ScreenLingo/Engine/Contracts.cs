using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ScreenLingo.Engine;

public interface ITranslationEngine
{
    Task<Translation> TranslateAsync(byte[] png, CancellationToken token);
    Task<Lesson> ExplainAsync(Translation translation, CancellationToken token, bool hasBasics = false);
}

public sealed record Translation(string Source, string Zh, string Lang)
{
    // Single sentences are leaves. Full text is assembled locally for quick reading and copying.
    [System.Text.Json.Serialization.JsonIgnore]
    public Translation[]? Sentences { get; init; }

    internal static Translation Group(Translation[] pairs)
    {
        if (pairs.Length == 1) return pairs[0];
        var lang = pairs.All(p => p.Lang == pairs[0].Lang) ? pairs[0].Lang : "mixed";
        return new Translation(string.Join("\n", pairs.Select(s => s.Source)),
            string.Join("\n", pairs.Select(s => s.Zh)), lang) { Sentences = pairs };
    }
}
public sealed record Lesson(Segment[] Segments, GrammarPoint[] Grammar, Word[] Words)
{
    public Lesson?[]? BySentence { get; init; }
    public static Lesson ForParagraph(Lesson?[] items) => new([], [], []) { BySentence = items };
}
public sealed record Segment(string Text, string Reading);
public sealed record GrammarPoint(string Quote, string Pattern, string Note,
    string Example = "", string ExampleZh = "", string Level = "focus", string Canonical = "");
public sealed record Word(string Surface, string Lemma, string Reading, string Pos, string Meaning,
    string Level = "focus");
internal enum LessonRetry { Never, Transient, Truncated, Timeout }
internal enum FailureKind { Other, ClientTimeout, ServiceTimeout, Http, Connection, InvalidResponse, Truncated, Partial, CliTimeout, Setup }

public sealed class TranslationException(string message) : Exception(message)
{
    internal LessonRetry Retry { get; }
    internal TimeSpan? RetryAfter { get; }
    internal FailureKind Kind { get; init; }
    internal int? HttpStatus { get; init; }

    internal TranslationException(string message, LessonRetry retry, TimeSpan? retryAfter = null) : this(message)
    {
        Retry = retry;
        RetryAfter = retryAfter;
    }
}
