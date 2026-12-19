using System;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using ScreenLingo.Engine;

namespace ScreenLingo.Study;

internal enum BookmarkState { New, OtherExample, Saved }

internal sealed record Bookmark(Translation Sentence, Word? Word, GrammarPoint? Grammar)
{
    internal static Bookmark For(Translation sentence, Word word) => new(sentence, word, null);
    internal static Bookmark For(Translation sentence, GrammarPoint grammar) => new(sentence, null, grammar);

    internal string Name => Word is { } w
        ? string.IsNullOrWhiteSpace(w.Lemma) ? w.Surface : w.Lemma
        : string.IsNullOrWhiteSpace(Grammar!.Canonical) ? Grammar.Pattern : Grammar.Canonical;
    internal string Fragment => Word?.Surface ?? Grammar!.Quote;
    private static string Normalize(string value) => value.Trim().Normalize(NormalizationForm.FormKC);
    // Keep case and internal spaces: US and us, or different English phrases, can differ.
    internal string Key => Identity(Sentence.Lang, Name, Word?.Reading ?? "", Word?.Pos ?? "");
    internal static string Identity(string language, string name, string reading, string pos) => JsonSerializer.Serialize(new[] {
        language, Normalize(name), Normalize(reading), Normalize(pos)
    });
    internal string Table => Word == null ? "Grammar" : "Vocabulary";
}

internal sealed partial class StudyBook(string path)
{
    internal bool Exists => File.Exists(path);
    internal static readonly StudyBook Local = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenLingo", "study.db"));

    private SqliteConnection Open(bool write)
    {
        if (write) Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var db = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = path, Pooling = false, ForeignKeys = true, DefaultTimeout = 2,
            Mode = write ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadOnly
        }.ToString());
        try { db.Open(); return db; }
        catch { db.Dispose(); throw; }
    }

    private static long Version(SqliteCommand cmd)
    {
        cmd.CommandText = "PRAGMA user_version";
        long version = (long)cmd.ExecuteScalar()!;
        if (version > 2) throw new InvalidDataException("学习本由较新版本创建，请升级译读。");
        return version;
    }

    private const string Schema = """
        CREATE TABLE Vocabulary(
            Id INTEGER PRIMARY KEY, IdentityKey TEXT NOT NULL UNIQUE,
            Language TEXT NOT NULL, Lemma TEXT NOT NULL, Reading TEXT NOT NULL,
            Pos TEXT NOT NULL, Meaning TEXT NOT NULL, CreatedAt TEXT DEFAULT CURRENT_TIMESTAMP);
        CREATE TABLE VocabularyExamples(
            Id INTEGER PRIMARY KEY, EntryId INTEGER NOT NULL REFERENCES Vocabulary ON DELETE CASCADE,
            Original TEXT NOT NULL, Translation TEXT NOT NULL, Fragment TEXT NOT NULL,
            Meaning TEXT NOT NULL, CreatedAt TEXT DEFAULT CURRENT_TIMESTAMP,
            UNIQUE(EntryId, Original, Fragment));
        CREATE TABLE Grammar(
            Id INTEGER PRIMARY KEY, IdentityKey TEXT NOT NULL UNIQUE,
            Language TEXT NOT NULL, Canonical TEXT NOT NULL, CreatedAt TEXT DEFAULT CURRENT_TIMESTAMP);
        CREATE TABLE GrammarExamples(
            Id INTEGER PRIMARY KEY, EntryId INTEGER NOT NULL REFERENCES Grammar ON DELETE CASCADE,
            Original TEXT NOT NULL, Translation TEXT NOT NULL, Fragment TEXT NOT NULL,
            Pattern TEXT NOT NULL, Note TEXT NOT NULL, Example TEXT NOT NULL, ExampleZh TEXT NOT NULL,
            CreatedAt TEXT DEFAULT CURRENT_TIMESTAMP, UNIQUE(EntryId, Original, Fragment));
        PRAGMA user_version=1;
        """;

    internal BookmarkState[] Lookup(Bookmark[] items) => LookupWithMastery(items).States;

    internal (BookmarkState[] States, bool[] Mastered) LookupWithMastery(Bookmark[] items)
    {
        var states = new BookmarkState[items.Length];
        var mastered = new bool[items.Length];
        if (!File.Exists(path)) return (states, mastered);
        using var db = Open(false);
        using var cmd = db.CreateCommand();
        long version = Version(cmd);
        if (version == 0) return (states, mastered);
        string level = version >= 2 ? "t.Mastery" : "0";
        for (int i = 0; i < items.Length; i++)
        {
            var item = items[i];
            cmd.Parameters.Clear();
            cmd.Parameters.AddWithValue("$key", item.Key);
            cmd.Parameters.AddWithValue("$original", item.Sentence.Source);
            cmd.Parameters.AddWithValue("$fragment", item.Fragment);
            // Table names come only from the two fixed model types.
            cmd.CommandText = $"""
                SELECT EXISTS(SELECT 1 FROM {item.Table}Examples e
                    WHERE e.EntryId=t.Id AND Original=$original AND Fragment=$fragment), {level}
                FROM {item.Table} t WHERE IdentityKey=$key
                """;
            using var row = cmd.ExecuteReader();
            if (!row.Read()) continue;
            states[i] = row.GetBoolean(0) ? BookmarkState.Saved : BookmarkState.OtherExample;
            mastered[i] = row.GetInt32(1) == 2;
        }
        return (states, mastered);
    }

    internal long Count()
    {
        if (!Exists) return 0;
        using var db = Open(false);
        using var cmd = db.CreateCommand();
        if (Version(cmd) == 0) return 0;
        cmd.CommandText = "SELECT (SELECT count(*) FROM Vocabulary) + (SELECT count(*) FROM Grammar)";
        return (long)cmd.ExecuteScalar()!;
    }

    internal void Save(Bookmark item) => SaveWithUndo(item);

    internal Action? SaveWithUndo(Bookmark item)
    {
        using var db = Open(true);
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        if (Version(cmd) == 0)
        {
            cmd.CommandText = Schema;
            cmd.ExecuteNonQuery();
        }
        cmd.Parameters.AddWithValue("$key", item.Key);
        cmd.Parameters.AddWithValue("$lang", item.Sentence.Lang);
        cmd.Parameters.AddWithValue("$name", item.Name);
        cmd.Parameters.AddWithValue("$original", item.Sentence.Source);
        cmd.Parameters.AddWithValue("$zh", item.Sentence.Zh);
        cmd.Parameters.AddWithValue("$fragment", item.Fragment);
        if (item.Word is { } word)
        {
            cmd.Parameters.AddWithValue("$reading", word.Reading);
            cmd.Parameters.AddWithValue("$pos", word.Pos);
            cmd.Parameters.AddWithValue("$meaning", word.Meaning);
            cmd.CommandText = """
                INSERT INTO Vocabulary(IdentityKey,Language,Lemma,Reading,Pos,Meaning)
                VALUES($key,$lang,$name,$reading,$pos,$meaning) ON CONFLICT(IdentityKey) DO NOTHING;
                INSERT INTO VocabularyExamples(EntryId,Original,Translation,Fragment,Meaning)
                SELECT Id,$original,$zh,$fragment,$meaning FROM Vocabulary WHERE IdentityKey=$key
                ON CONFLICT(EntryId,Original,Fragment) DO NOTHING;
                """;
        }
        else
        {
            var point = item.Grammar!;
            cmd.Parameters.AddWithValue("$pattern", point.Pattern);
            cmd.Parameters.AddWithValue("$note", point.Note);
            cmd.Parameters.AddWithValue("$example", point.Example);
            cmd.Parameters.AddWithValue("$exampleZh", point.ExampleZh);
            cmd.CommandText = """
                INSERT INTO Grammar(IdentityKey,Language,Canonical)
                VALUES($key,$lang,$name) ON CONFLICT(IdentityKey) DO NOTHING;
                INSERT INTO GrammarExamples(EntryId,Original,Translation,Fragment,Pattern,Note,Example,ExampleZh)
                SELECT Id,$original,$zh,$fragment,$pattern,$note,$example,$exampleZh FROM Grammar WHERE IdentityKey=$key
                ON CONFLICT(EntryId,Original,Fragment) DO NOTHING;
                """;
        }
        int changed = cmd.ExecuteNonQuery();
        cmd.CommandText = "SELECT last_insert_rowid() WHERE changes() = 1";
        object? inserted = cmd.ExecuteScalar();
        tx.Commit();
        if (changed > 0) DailyBackup();
        return inserted is long id ? () => UndoSave(item, id, changed == 2) : null;
    }

    // Only remove the example this click actually inserted, never an older entry's other contexts.
    private void UndoSave(Bookmark item, long id, bool newEntry)
    {
        using var db = Open(true);
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        long version = Version(cmd);
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$key", item.Key);
        cmd.Parameters.AddWithValue("$original", item.Sentence.Source);
        cmd.Parameters.AddWithValue("$fragment", item.Fragment);
        cmd.CommandText = $"""
            DELETE FROM {item.Table}Examples WHERE Id=$id AND Original=$original AND Fragment=$fragment
            AND EntryId=(SELECT Id FROM {item.Table} WHERE IdentityKey=$key) RETURNING EntryId
            """;
        if (cmd.ExecuteScalar() is not long parent) throw new InvalidDataException("收藏已变化，无法撤销。");
        cmd.Parameters.AddWithValue("$parent",parent);
        cmd.CommandText = $"SELECT count(*) FROM {item.Table}Examples WHERE EntryId=$parent";
        if ((long)cmd.ExecuteScalar()! == 0)
        {
            cmd.CommandText = $"DELETE FROM {item.Table} WHERE Id=$parent" +
                (version == 2 ? " AND Memo='' AND Mastery=0" : "");
            if (!newEntry || cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("收藏已变化，无法撤销。");
        }
        tx.Commit();
        DailyBackup();
    }
}
