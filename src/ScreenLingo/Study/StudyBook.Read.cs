using System.Collections.Generic;
using System.IO;

namespace ScreenLingo.Study;

internal sealed record Entry(long Id, bool Grammar, string Name, string Language, string Reading,
    string Pos, string Summary, long Count, string Created);
internal sealed record Context(string Original, string Translation, string Fragment, string Note,
    string Pattern, string Example, string ExampleZh, string Created);
internal sealed record BookPage(long Words, long Grammar, List<Entry> Entries);

internal sealed partial class StudyBook
{
    internal const int PageSize = 30;

    internal BookPage Browse(bool grammar, int page)
    {
        if (!Exists) return new(0, 0, []);
        using var db = Open(false);
        using var tx = db.BeginTransaction(deferred: true);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        if (Version(cmd) == 0) return new(0, 0, []);
        cmd.CommandText = "SELECT count(*) FROM Vocabulary";
        long words = (long)cmd.ExecuteScalar()!;
        cmd.CommandText = "SELECT count(*) FROM Grammar";
        long points = (long)cmd.ExecuteScalar()!;
        string table = grammar ? "Grammar" : "Vocabulary";
        string fields = grammar
            ? "Canonical, '', '', (SELECT Note FROM GrammarExamples WHERE EntryId=t.Id ORDER BY Id DESC LIMIT 1)"
            : "Lemma, Reading, Pos, Meaning";
        cmd.CommandText = $"""
            SELECT Id, Language, {fields},
                (SELECT count(*) FROM {table}Examples WHERE EntryId=t.Id),
                date(CreatedAt,'localtime')
            FROM {table} t ORDER BY Id DESC LIMIT $limit OFFSET $offset
            """;
        cmd.Parameters.AddWithValue("$limit", PageSize);
        cmd.Parameters.AddWithValue("$offset", (long)page * PageSize);
        using var rows = cmd.ExecuteReader();
        List<Entry> entries = [];
        while (rows.Read())
            entries.Add(new(rows.GetInt64(0), grammar, rows.GetString(2), rows.GetString(1),
                rows.GetString(3), rows.GetString(4), rows.GetString(5), rows.GetInt64(6), rows.GetString(7)));
        return new(words, points, entries);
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
            FROM {table} WHERE EntryId=$id ORDER BY Id DESC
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
