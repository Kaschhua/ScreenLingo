using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace ScreenLingo.Study;

internal sealed partial class StudyBook
{
    // Leave legacy libraries untouched until the user explicitly edits an entry.
    private void Write(Action<SqliteCommand> change)
    {
        using var db = Open(true);
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        long version = Version(cmd);
        if (version == 0) throw new InvalidDataException("学习本已变化，请重新打开。");
        if (version == 1)
        {
            Recovery(Snapshot(cmd), "BeforeUpgrade");
            Upgrade(cmd);
        }
        change(cmd);
        tx.Commit();
        DailyBackup();
    }

    private static void Upgrade(SqliteCommand cmd)
    {
        cmd.CommandText = """
                ALTER TABLE Vocabulary ADD COLUMN Mastery INTEGER NOT NULL DEFAULT 0 CHECK(Mastery BETWEEN 0 AND 2);
                ALTER TABLE Vocabulary ADD COLUMN Memo TEXT NOT NULL DEFAULT '';
                ALTER TABLE Grammar ADD COLUMN Mastery INTEGER NOT NULL DEFAULT 0 CHECK(Mastery BETWEEN 0 AND 2);
                ALTER TABLE Grammar ADD COLUMN Memo TEXT NOT NULL DEFAULT '';
                PRAGMA user_version=2;
                """;
        cmd.ExecuteNonQuery();
    }

    private static void Target(SqliteCommand cmd, Entry entry)
    {
        cmd.Parameters.AddWithValue("$id", entry.Id);
        cmd.Parameters.AddWithValue("$key", entry.Key);
        cmd.Parameters.AddWithValue("$oldLevel", entry.Level);
        cmd.Parameters.AddWithValue("$oldMemo", entry.Memo);
    }
    private const string Match = " WHERE Id=$id AND IdentityKey=$key AND Mastery=$oldLevel AND Memo=$oldMemo";

    internal void Edit(Entry entry, int level, string memo) => Write(cmd =>
    {
        Target(cmd, entry);
        cmd.Parameters.AddWithValue("$level", level);
        cmd.Parameters.AddWithValue("$memo", memo);
        string table = entry.Grammar ? "Grammar" : "Vocabulary";
        cmd.CommandText = $"UPDATE {table} SET Mastery=$level, Memo=$memo" + Match;
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("条目已变化，请重新打开后编辑。");
    });

    internal Action Delete(Entry entry)
    {
        string table = entry.Grammar ? "Grammar" : "Vocabulary";
        string fields = entry.Grammar ? "Canonical" : "Lemma,Reading,Pos,Meaning";
        string detail = entry.Grammar ? "Pattern,Note,Example,ExampleZh" : "Meaning";
        // Snapshot only the chosen entry, in memory. The deletion commits immediately.
        var snapshot = new List<(string Sql, object[] Values)>();
        Write(cmd =>
        {
            Target(cmd, entry);
            void Capture(string name, string columns, string where)
            {
                cmd.CommandText = $"SELECT {columns} FROM {name} {where} ORDER BY Id";
                using var rows = cmd.ExecuteReader();
                string args = string.Join(",", Enumerable.Range(0, rows.FieldCount).Select(i => "$v" + i));
                while (rows.Read())
                {
                    object[] values = new object[rows.FieldCount];
                    rows.GetValues(values);
                    snapshot.Add(($"INSERT INTO {name}({columns}) VALUES({args})", values));
                }
            }
            Capture(table, $"Id,IdentityKey,Language,{fields},CreatedAt,Mastery,Memo", Match);
            if (snapshot.Count != 1) throw new InvalidDataException("条目已变化，请重新打开。");
            Capture(table + "Examples", $"Id,EntryId,Original,Translation,Fragment,{detail},CreatedAt", "WHERE EntryId=$id");
            cmd.CommandText = $"DELETE FROM {table}" + Match;
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("未能移除条目。");
        });
        return () => Write(cmd =>
        {
            foreach (var (sql, values) in snapshot)
            {
                cmd.Parameters.Clear();
                cmd.CommandText = sql;
                for (int i = 0; i < values.Length; i++) cmd.Parameters.AddWithValue("$v" + i, values[i]);
                cmd.ExecuteNonQuery();
            }
        });
    }
}
