using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using ScreenLingo.Engine;
using ScreenLingo.Study;

namespace ScreenLingo.Checks;

internal static partial class Program
{
    private static void CheckTransfer()
    {
        var folder = Directory.CreateTempSubdirectory("ScreenLingo-Transfer-");
        string FileAt(string name) => Path.Combine(folder.FullName,name);
        static void Reject(Action fn)
        {
            try { fn(); throw new Exception("invalid transfer accepted"); }
            catch (InvalidDataException) { }
        }
        try
        {
            var french = ModelOutput.ParseTranslation("""{"source":"Bonjour !","zh":"你好！","lang":"FR-fr"}""");
            Assert(french.Lang == "fr" && LanguageCode.Parse("eng") == "en" && LanguageCode.Parse("ko_KR") == "ko"
                && LanguageCode.Parse("zh-Hant-TW") == "zh" && LanguageCode.Parse("yue") == "yue"
                && LanguageCode.Parse("mixed") == "mixed" && LanguageCode.Parse("und") == "other"
                && LanguageCode.Parse("bad-code!") == "other" && LanguageCode.Parse(null) == "other", "language tags");
            Assert(LanguageCode.Label("fr") == "法语" && LanguageCode.Label("en") == "英语"
                && LanguageCode.Label("ja") == "日语", "Chinese language labels");
            var paragraph = ModelOutput.ParseTranslation("""
                {"sentences":[{"source":"Bonjour !","zh":"你好！","lang":"fr"},
                              {"source":"Hello!","zh":"你好！","lang":"EN-US"}]}
                """);
            Assert(paragraph.Lang == "mixed" && paragraph.Sentences!.Select(s => s.Lang).SequenceEqual(["fr","en"]),
                "preserve sentence languages in a multilingual paragraph");
            var poly = new StudyBook(FileAt("poly/study.db"));
            var greeting = new Word("Bonjour","bonjour","","感叹词","你好");
            poly.Save(Bookmark.For(french, greeting));
            poly.Save(Bookmark.For(french with { Source="Bonjour, Alice !" },greeting));
            poly.Save(Bookmark.For(french with { Source="Merci !" },new Word("Merci","merci","","感叹词","谢谢")));
            poly.Save(Bookmark.For(Sample,Details.Words[0]));
            foreach (var tag in new[] { "ko", "mixed", "other", "yue" })
                poly.Save(Bookmark.For(Sample with { Lang=tag },Details.Grammar[0]));
            var page = poly.Browse(false,0,new(Query:"does not exist",Level:2,Language:"ja"));
            Assert(page.Matches == 0 && page.Languages.SequenceEqual([new LanguageCount("fr",2),new("ja",1)]),
                "tab language counts independent of examples, search and filters");
            var subset = poly.Snapshot(false,new(Language:"fr"));
            Assert(subset.Words == 2 && subset.Grammar == 0 && subset.Examples == 3, "filtered language export");
            var multi = poly.Snapshot();
            Reject(() => (multi with { Items=[multi.Items[0] with { Language="bad-code" }] }).Validate());
            StudyBook.SaveJson(FileAt("languages.json"),multi);
            var restored = new StudyBook(FileAt("restored/study.db"));
            restored.Import(ImportPlan.Create(restored.Snapshot(),BookArchive.Load(FileAt("languages.json")),false,false));
            Assert(restored.Snapshot().SameData(multi) && restored.Browse(true,0).Languages.Select(x=>x.Code)
                .SequenceEqual(["ko","mixed","other","yue"]), "language backup and restore");
            Console.WriteLine("PASS language tags, Chinese labels, counts, export and restore");

            var a = new StudyBook(FileAt("a/study.db"));
            var b = new StudyBook(FileAt("b/study.db"));
            var word = Bookmark.For(Sample,Details.Words[0]);
            var grammar = Bookmark.For(Sample,Details.Grammar[0]);
            a.Save(word);
            a.Save(grammar);
            var v1 = a.Snapshot();
            Assert(a.Backups().Length == 1 && BookArchive.Load(a.Backups()[0].FullName).Words == 1, "daily backup");
            a.Edit(a.Browse(false,0).Entries.Single(),2,"=1+1\r\n日本語,\"引号\"\t<script>🗻");
            a.Edit(a.Browse(true,0).Entries.Single(),1,"语法");
            Assert(a.Backups().Length == 2 && BookArchive.Load(a.Backups().Single(f =>
                f.Name.StartsWith("BeforeUpgrade")).FullName).SameData(v1), "upgrade recovery");
            string json = FileAt("travel.json");
            var original = a.Snapshot();
            StudyBook.SaveJson(json, original);
            var incoming = BookArchive.Load(json);
            Assert(original.SameData(incoming), "JSON full roundtrip");
            var empty = b.Snapshot();
            var first = ImportPlan.Create(empty,incoming,false,false);
            Assert(first.AddedWords == 1 && first.AddedGrammar == 1 && first.AddedExamples == 2 && !b.Exists, "preview only");
            string initial = b.Import(first);
            Assert(BookArchive.Load(initial).Items.Count == 0 && b.Snapshot().SameData(original), "fresh restore");
            b.Edit(b.Browse(false,0).Entries.Single(),1,"本地");
            b.Save(Bookmark.For(new Translation("この傘は？","这把伞呢？","ja"),Details.Words[0]));
            var stale = ImportPlan.Create(b.Snapshot(),incoming,false,false);
            b.Save(Bookmark.For(Sample,Details.Words[1]));
            Reject(() => b.Import(stale));
            var local = b.Snapshot();
            var merge = ImportPlan.Create(local,incoming,false,false);
            Assert(merge.Conflicts == 1 && merge.Duplicates == 2, "conflict preview");
            var recovery = b.Import(merge);
            Assert(BookArchive.Load(recovery).SameData(local),"before import");
            var merged = b.Snapshot();
            var chosen = merged.Items.Single(i => i.Name == word.Name);
            Assert(chosen.Memo.Contains("本地") && chosen.Memo.Contains("日本語") && chosen.Level == 1 &&
                chosen.Examples.Count == 2, "retain local, both notes and contexts");
            for (int n=0; n<3; n++) b.Import(ImportPlan.Create(b.Snapshot(),incoming,false,false));
            Assert(b.Snapshot().SameData(merged),"triple import idempotent");
            b.Import(ImportPlan.Create(merged,incoming,false,true));
            Assert(b.Browse(false,0,new(Level:2)).Matches == 1,"prefer incoming mastery");
            var before = b.Snapshot();
            var replace = ImportPlan.Create(before,incoming,true,false);
            using (var db = new SqliteConnection(new SqliteConnectionStringBuilder {
                DataSource = FileAt("b/study.db"), Pooling=false }.ToString()))
            {
                db.Open();
                using var cmd = db.CreateCommand();
                cmd.CommandText = "CREATE TRIGGER stop BEFORE INSERT ON GrammarExamples BEGIN SELECT RAISE(ABORT,'stop'); END;";
                cmd.ExecuteNonQuery();
                try { b.Import(replace); throw new Exception("expected failure"); }
                catch (SqliteException e) when (e.SqliteErrorCode == 19) { }
                Assert(before.SameData(b.Snapshot()),"transaction rollback");
                cmd.CommandText="DROP TRIGGER stop";
                cmd.ExecuteNonQuery();
            }
            var restore = b.Import(replace);
            Assert(b.Snapshot().SameData(incoming) && BookArchive.Load(restore).SameData(before), "replace");
            b.Import(ImportPlan.Create(b.Snapshot(), BookArchive.Load(restore), true, false));
            Assert(b.Snapshot().SameData(before), "restore recovery point");
            string bad = FileAt("bad.json");
            File.WriteAllText(bad,"{bad");
            Reject(() => BookArchive.Load(bad));
            Reject(() => (incoming with { Format=2 }).Validate());
            Reject(() => (incoming with { Items=[chosen,chosen] }).Validate());
            Reject(() => (incoming with { Items=[chosen with { Level=4 }] }).Validate());
            Reject(() => (incoming with { Items=[chosen with { Memo=new string('x',65537) }] }).Validate());
            try { StudyBook.AtomicWrite(json, _ => throw new IOException("disk full")); }
            catch (IOException) { }
            Assert(BookArchive.Load(json).SameData(original),"atomic export");
            string csv=FileAt("items.csv"), tsv=FileAt("cards.tsv");
            StudyExport.Csv(csv,incoming,true);
            Assert(File.ReadAllBytes(csv).Take(3).SequenceEqual(new byte[]{239,187,191}) &&
                File.ReadAllText(csv).Contains("'=1+1") && File.ReadAllText(csv).Contains("\"\"引号\"\""),"CSV BOM escaping");
            StudyExport.Anki(tsv,incoming,false);
            var lines = File.ReadAllLines(tsv);
            Assert(lines.Length == 4 && lines.Skip(2).All(l => l.Count(c => c=='\t') == 1) &&
                lines[2].Contains("&lt;script&gt;"), "Anki HTML escape");
            StudyExport.Anki(tsv,merged,true);
            Assert(File.ReadAllLines(tsv).Length == merged.Examples+2 && File.ReadAllText(tsv).Contains("＿＿＿"),"blank cards");
            for (int i=0;i<32;i++)
                a.Save(Bookmark.For(Sample,Details.Words[0] with { Lemma = "filter"+i }));
            Assert(a.Snapshot(false,new("filter")).Items.Count == 32, "all filtered pages");
            var c = new StudyBook(FileAt("c/study.db"));
            c.SetAutomatic(false);
            c.Save(word);
            Assert(c.Backups().Length == 0 && !c.Automatic, "disabled daily");
            c.SetAutomatic(true);
            string dir = Directory.CreateDirectory(Path.Combine(c.BackupRoot,"Daily")).FullName;
            for (int i=1; i<=8; ++i) File.WriteAllText(Path.Combine(dir,$"2001-01-{i:D2}.json"),"demo");
            c.Save(grammar);
            Assert(c.Backups().Length == 7, "daily retention");
            File.WriteAllText(Path.Combine(c.BackupRoot,"Recovery"),"blocked");
            var state = c.Snapshot();
            Reject(() => c.Import(ImportPlan.Create(state,empty,true,false)));
            Assert(state.SameData(c.Snapshot()), "failed backup prevents overwrite");
            Console.WriteLine("PASS backup, merge, restore, conflicts, rollback, retention, filtered CSV and Anki");
        }
        finally { folder.Delete(true); }
    }
}
