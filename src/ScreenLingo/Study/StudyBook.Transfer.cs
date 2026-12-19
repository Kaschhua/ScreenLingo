using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace ScreenLingo.Study;

internal sealed partial class StudyBook
{
    internal BookArchive Snapshot(bool? grammar = null, BookFilter? filter = null)
    {
        if (!Exists) return new(1, DateTimeOffset.Now, []);
        using var db = Open(false);
        using var transaction = db.BeginTransaction(deferred:true);
        using var cmd = db.CreateCommand();
        cmd.Transaction = transaction;
        var data = Snapshot(cmd);
        if (grammar == null) return data;
        var entries = Browse(cmd, grammar.Value, null, filter).Entries;
        var index = data.Items.Where(i => i.Grammar == grammar).ToDictionary(i => i.Key);
        return data with { Items = entries.Select(e => index[e.Key]).ToList() };
    }

    private static BookArchive Snapshot(SqliteCommand cmd)
    {
        var result = new BookArchive(1, DateTimeOffset.Now, []);
        long version = Version(cmd);
        if (version == 0) return result;
        foreach (bool grammar in new[] { false, true })
        {
            string table = grammar ? "Grammar" : "Vocabulary";
            string fields = grammar ? "t.Canonical,'','',''" : "t.Lemma,t.Reading,t.Pos,t.Meaning";
            string meta = version == 1 ? "0,''" : "t.Mastery,t.Memo";
            string sample = grammar ? "e.Note,e.Pattern,e.Example,e.ExampleZh" : "e.Meaning,'','',''";
            cmd.CommandText = $"""
                SELECT t.Id,t.Language,{fields},{meta},t.CreatedAt,t.IdentityKey,
                       e.Original,e.Translation,e.Fragment,{sample},e.CreatedAt
                FROM {table} t LEFT JOIN {table}Examples e ON e.EntryId=t.Id
                ORDER BY t.Id,e.Id
                """;
            using var rows = cmd.ExecuteReader();
            long? previous = null;
            while (rows.Read())
            {
                if (previous != rows.GetInt64(0))
                {
                    previous = rows.GetInt64(0);
                    var item = new ArchiveItem(grammar,rows.GetString(1),rows.GetString(2),rows.GetString(3),
                        rows.GetString(4),rows.GetString(5),rows.GetInt32(6),rows.GetString(7),rows.GetString(8),[]);
                    if (item.Key != rows.GetString(9)) throw new InvalidDataException("条目标识异常，已停止操作。");
                    result.Items.Add(item);
                }
                if (rows.IsDBNull(10)) throw new InvalidDataException("学习本缺少关联例句。");
                result.Items[^1].Examples.Add(new(rows.GetString(10),rows.GetString(11),rows.GetString(12),
                    rows.GetString(13),rows.GetString(14),rows.GetString(15),rows.GetString(16),rows.GetString(17)));
            }
        }
        return result;
    }

    internal string Import(ImportPlan plan)
    {
        // Check size before changing the library so the result can be backed up again.
        plan.After.Encode();
        using var db = Open(true);
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        var before = Snapshot(cmd);
        if (!before.SameData(plan.Before)) throw new InvalidDataException("预览后学习数据已变化，请重新选择备份并确认。");
        string recovery = Recovery(before, plan.Replace ? "BeforeRestore" : "BeforeImport");
        long version = Version(cmd);
        if (version == 0)
        {
            cmd.CommandText = Schema;
            cmd.ExecuteNonQuery();
        }
        if (version < 2) Upgrade(cmd);
        if (plan.Replace)
        {
            cmd.CommandText = "DELETE FROM Vocabulary; DELETE FROM Grammar;";
            cmd.ExecuteNonQuery();
        }
        // Merge plans reuse unmodified local items. Leave their rows and IDs alone.
        var untouched = new HashSet<ArchiveItem>(plan.Before.Items, ReferenceEqualityComparer.Instance);
        foreach (var item in plan.After.Items)
            if (plan.Replace || !untouched.Contains(item)) Put(cmd, item);
        tx.Commit();
        DailyBackup();
        return recovery;
    }

    private static void Put(SqliteCommand cmd, ArchiveItem item)
    {
        cmd.Parameters.Clear();
        void Bind(string key, object value) => cmd.Parameters.AddWithValue("$" + key, value);
        Bind("key",item.Key);
        Bind("lang",item.Language);
        Bind("name",item.Name);
        Bind("date",item.Created);
        Bind("level",item.Level);
        Bind("memo",item.Memo);
        string table = item.Grammar ? "Grammar" : "Vocabulary";
        string fields = item.Grammar ? "Canonical" : "Lemma,Reading,Pos,Meaning";
        string values = item.Grammar ? "$name" : "$name,$reading,$pos,$meaning";
        if (!item.Grammar)
        {
            Bind("reading",item.Reading);
            Bind("pos",item.Pos);
            Bind("meaning",item.Meaning);
        }
        cmd.CommandText = $"""
            INSERT INTO {table}(IdentityKey,Language,CreatedAt,Mastery,Memo,{fields})
            VALUES($key,$lang,$date,$level,$memo,{values})
            ON CONFLICT(IdentityKey) DO UPDATE SET CreatedAt=$date,Mastery=$level,Memo=$memo
            RETURNING Id
            """;
        long id = (long)cmd.ExecuteScalar()!;
        foreach (var e in item.Examples)
        {
            cmd.Parameters.Clear();
            Bind("id",id);
            Bind("source",e.Original);
            Bind("zh",e.Translation);
            Bind("fragment",e.Fragment);
            Bind("date",e.Created);
            Bind("note",e.Note);
            if (item.Grammar)
            {
                Bind("pattern",e.Pattern);
                Bind("example",e.Example);
                Bind("extraZh",e.ExampleZh);
            }
            string columns = item.Grammar ? "Pattern,Note,Example,ExampleZh" : "Meaning";
            string args = item.Grammar ? "$pattern,$note,$example,$extraZh" : "$note";
            string updates = item.Grammar ? "Note=$note,Example=$example,ExampleZh=$extraZh" : "Meaning=$note";
            cmd.CommandText = $"""
                INSERT INTO {table}Examples(EntryId,Original,Translation,Fragment,CreatedAt,{columns})
                VALUES($id,$source,$zh,$fragment,$date,{args})
                ON CONFLICT(EntryId,Original,Fragment) DO UPDATE SET CreatedAt=$date,{updates}
                """;
            cmd.ExecuteNonQuery();
        }
    }
}
