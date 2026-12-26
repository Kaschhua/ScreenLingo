using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;

namespace ScreenLingo.Study;

internal sealed record Entry(long Id, bool Grammar, string Name, string Language, string Reading,
    string Pos, string Summary, long Count, string Created, string Key, int Level, string Memo);
internal sealed record Context(string Original, string Translation, string Fragment, string Note,
    string Pattern, string Example, string ExampleZh, string Created);
internal sealed record LanguageCount(string Code, long Count);
internal sealed record BookPage(long Words, long Grammar, List<Entry> Entries, long Matches = 0)
{
    internal IReadOnlyList<LanguageCount> Languages { get; init; } = [];
}
internal sealed record BookFilter(string Query = "", int Level = -1, string Language = "", int Order = 0);

internal sealed partial class StudyBook
{
    internal const int PageSize = 30;

    internal BookPage Browse(bool grammar, int page, BookFilter? filter = null)
    {
        if (!Exists) return new(0, 0, []);
        using var db = Open(false);
        using var tx = db.BeginTransaction(deferred: true);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        return Browse(cmd, grammar, page, filter);
    }

    private static BookPage Browse(SqliteCommand cmd, bool grammar, int? page, BookFilter? filter)
    {
        long version = Version(cmd);
        if (version == 0) return new(0, 0, []);
        cmd.CommandText = "SELECT count(*) FROM Vocabulary";
        long words = (long)cmd.ExecuteScalar()!;
        cmd.CommandText = "SELECT count(*) FROM Grammar";
        long points = (long)cmd.ExecuteScalar()!;
        string table = grammar ? "Grammar" : "Vocabulary";
        // Count entries across the whole tab, independent of pagination, search and example count.
        List<LanguageCount> languages = [];
        if (page.HasValue)
        {
            cmd.CommandText = $"SELECT Language, COUNT(*) FROM {table} GROUP BY Language ORDER BY COUNT(*) DESC, Language";
            using var counts = cmd.ExecuteReader();
            while (counts.Read()) languages.Add(new(counts.GetString(0), counts.GetInt64(1)));
        }
        string fields = grammar
            ? "Canonical, '', '', (SELECT Note FROM GrammarExamples WHERE EntryId=t.Id ORDER BY CreatedAt DESC, Id DESC LIMIT 1)"
            : "Lemma, Reading, Pos, Meaning";
        filter ??= new();
        string level = version == 1 ? "0" : "t.Mastery";
        string memo = version == 1 ? "''" : "t.Memo";
        string name = grammar ? "Canonical" : "Lemma || char(10) || Reading || char(10) || Pos || char(10) || Meaning";
        string examples = grammar ? "Pattern || char(10) || Note || char(10) || Example || char(10) || ExampleZh" : "Meaning";
        string where = $"""
            FROM {table} t WHERE ($level=-1 OR {level}=$level)
            AND ($lang='' OR Language=$lang)
            AND ($q='' OR instr(lower({name} || char(10) || {memo}),lower($q))>0
                OR EXISTS(SELECT 1 FROM {table}Examples e WHERE e.EntryId=t.Id AND
                instr(lower(Fragment || char(10) || Original || char(10) || Translation || char(10) || {examples}),lower($q))>0))
            """;
        cmd.Parameters.AddWithValue("$q", filter.Query.Trim());
        cmd.Parameters.AddWithValue("$lang", filter.Language);
        cmd.Parameters.AddWithValue("$level", filter.Level);
        cmd.CommandText = "SELECT count(*) " + where;
        long matches = (long)cmd.ExecuteScalar()!;
        string order = filter.Order switch { 1 => "t.CreatedAt, t.Id", 2 => "ExampleCount DESC, t.CreatedAt DESC, t.Id DESC", _ => "t.CreatedAt DESC, t.Id DESC" };
        cmd.CommandText = $"""
            SELECT Id, Language, {fields},
                (SELECT count(*) FROM {table}Examples WHERE EntryId=t.Id) AS ExampleCount,
                date(CreatedAt,'localtime'), IdentityKey, {level}, {memo}
            {where} ORDER BY {order} LIMIT $limit OFFSET $offset
            """;
        cmd.Parameters.AddWithValue("$limit", page == null ? -1 : PageSize);
        cmd.Parameters.AddWithValue("$offset", (long)(page ?? 0) * PageSize);
        using var rows = cmd.ExecuteReader();
        List<Entry> entries = [];
        while (rows.Read())
            entries.Add(new(rows.GetInt64(0), grammar, rows.GetString(2), rows.GetString(1),
                rows.GetString(3), rows.GetString(4), rows.GetString(5), rows.GetInt64(6), rows.GetString(7),
                rows.GetString(8), rows.GetInt32(9), rows.GetString(10)));
        return new BookPage(words, points, entries, matches) { Languages = languages };
    }

    internal List<Context> Examples(Entry entry)
    {
        using var db = Open(false);
        using var cmd = db.CreateCommand();
        Version(cmd);
        string fields = entry.Grammar ? "Note, Pattern, Example, ExampleZh" : "Meaning, '', '', ''";
        string table = entry.Grammar ? "GrammarExamples" : "VocabularyExamples";
        cmd.CommandText = $"""
            SELECT Original, Translation, Fragment, {fields}, date(CreatedAt,'localtime')
            FROM {table} WHERE EntryId=$id ORDER BY CreatedAt DESC, Id DESC
            """;
        cmd.Parameters.AddWithValue("$id", entry.Id);
        using var rows = cmd.ExecuteReader();
        List<Context> items = [];
        while (rows.Read())
            items.Add(new(rows.GetString(0), rows.GetString(1), rows.GetString(2), rows.GetString(3),
                rows.GetString(4), rows.GetString(5), rows.GetString(6), rows.GetString(7)));
        if (items.Count == 0) throw new InvalidDataException("找不到此条目，请返回列表重新打开。");
        return items;
    }
}
