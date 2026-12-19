using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using ScreenLingo.Engine;
using ScreenLingo.Study;

namespace ScreenLingo.Checks;

internal static partial class Program
{
    private static void CheckStudyBook()
    {
        var folder = Directory.CreateTempSubdirectory("ScreenLingo-");
        try
        {
            string path = Path.Combine(folder.FullName, "study.db");
            var book = new StudyBook(path);
            Assert(book.Browse(false, 0).Words == 0 && !book.Exists, "empty list does not create database");
            var a = new Translation("まだ覚えております。", "我还记得。", "ja");
            var b = new Translation("技を覚えた。", "学会了技能。", "ja");
            var w = new Word("覚えて", "覚える", "おぼえる", "动词", "记得");
            var g = new GrammarPoint("覚えております", "动词て形 + おります", "状态持续",
                "東京に住んでおります。", "我住在东京。", "basic", "～ております");
            var first = Bookmark.For(a, w);
            var next = Bookmark.For(b, w with { Surface = "覚えた", Meaning = "学会" });
            var point = Bookmark.For(a, g);
            var other = Bookmark.For(new Translation("働いております。", "我在工作。", "ja"),
                g with { Pattern = "Vて＋おります", Quote = "働いております", Note = "动作进行" });
            var scratch = new StudyBook(Path.Combine(folder.FullName, "undo", "study.db"));
            Assert(scratch.Count() == 0 && !scratch.Exists, "counter is read-only");
            var undoWord = scratch.SaveWithUndo(first);
            Assert(undoWord != null && scratch.Count() == 1 && scratch.SaveWithUndo(first) == null,
                "duplicate save cannot undo a prior entry");
            var undoExample = scratch.SaveWithUndo(next);
            var undoGrammar = scratch.SaveWithUndo(point);
            Assert(scratch.Count() == 2 && undoExample != null && undoGrammar != null, "count distinct entries");
            undoExample!();
            Assert(scratch.Lookup([first,next,point]).SequenceEqual(new[] { BookmarkState.Saved,
                BookmarkState.OtherExample, BookmarkState.Saved }), "undo preserves the original example");
            undoWord!();
            undoGrammar!();
            Assert(scratch.Count() == 0, "undo new entries");
            Assert(book.Lookup([first, point]).All(x => x == BookmarkState.New) && !book.Exists, "passive view");
            Parallel.Invoke(() => book.Save(first), () => book.Save(first), () => book.Save(point));
            Assert(book.Lookup([first,next,point,other]).SequenceEqual(new[] { BookmarkState.Saved,
                BookmarkState.OtherExample, BookmarkState.Saved, BookmarkState.OtherExample }), "initial states");
            book.Save(next);
            book.Save(other);
            book.Save(other);
            book.Save(Bookmark.For(a, w with { Reading = "別の読み" }));
            book.Save(Bookmark.For(a, g with { Canonical = "", Pattern = "別の構造" }));
            Assert(new StudyBook(path).Lookup([first,next,point,other]).All(x => x == BookmarkState.Saved), "reopen");
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder {
                DataSource = path, Pooling = false }.ToString());
            db.Open();
            using var cmd = db.CreateCommand();
            long Count(string query)
            {
                cmd.CommandText = "SELECT count(*) FROM " + query;
                return (long)cmd.ExecuteScalar()!;
            }
            Assert(Count("Vocabulary") == 2 && Count("VocabularyExamples") == 3 &&
                Count("Grammar") == 2 && Count("GrammarExamples") == 3, "entries and examples");
            Assert(Count("VocabularyExamples WHERE Original='技を覚えた。' AND Translation='学会了技能。' AND Meaning='学会'") == 1 &&
                Count("GrammarExamples WHERE Note='动作进行' AND ExampleZh='我住在东京。' AND Fragment='働いております'") == 1,
                "sentence, grammar and example retained");
            cmd.CommandText = "CREATE TRIGGER fail BEFORE INSERT ON VocabularyExamples BEGIN SELECT RAISE(ABORT,'test'); END;";
            cmd.ExecuteNonQuery();
            var retry = Bookmark.For(new Translation("It's OK.", "没事。", "en"),
                new Word("It's", "it's", "", "短语", "这是"));
            try { book.Save(retry); throw new Exception("expected write failure"); }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19) { }
            Assert(Count("Vocabulary") == 2, "failed transaction rolled back");
            cmd.CommandText = "DROP TRIGGER fail";
            cmd.ExecuteNonQuery();
            book.Save(retry);
            var list = book.Browse(false, 0);
            Assert(list.Words == 3 && list.Grammar == 2 && list.Entries.First().Name == "it's"
                && book.Examples(list.Entries.Last()).First().Note == "学会", "word order and meanings");
            var points = book.Browse(true, 0);
            var contexts = book.Examples(points.Entries.Last());
            Assert(contexts.Count == 2 && contexts.First().Original == "働いております。" &&
                contexts.Last().ExampleZh == "我住在东京。", "grammar history");
            Assert(book.Browse(false, 0, new("IT'S",0,"en")).Matches == 1 &&
                book.Browse(true, 0, new("东京")).Matches == 2 &&
                book.Browse(false, 0, new("覚えた")).Matches == 1 &&
                book.Browse(false, 0, new("おぼえる")).Matches == 1, "v1 search fields");
            var original = list.Entries.Last();
            try { book.Edit(original, 8, "invalid"); throw new Exception("bad level accepted"); }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19) { }
            cmd.CommandText = "PRAGMA user_version";
            Assert((long)cmd.ExecuteScalar()! == 1, "migration rollback");
            book.Edit(original, 2, "100%_新技能");
            var changed = new StudyBook(path).Browse(false, 0, new("%_",2,"ja")).Entries.Single();
            Assert(changed.Id == original.Id && changed.Memo == "100%_新技能" &&
                book.Browse(false, 0, new(Order:1)).Entries.First().Id == original.Id &&
                book.Browse(false, 0, new(Order:2)).Entries.First().Id == original.Id, "combined filters, literal and sort");
            try { book.Delete(original); throw new Exception("stale delete"); } catch (InvalidDataException) { }
            var undo = book.Delete(changed);
            Assert(Count("VocabularyExamples") == 2 && book.Lookup([first])[0] == BookmarkState.New, "cascade");
            undo();
            Assert(book.Examples(changed).Count == 2 && book.Browse(false,0,new(Level:2)).Entries.Single() == changed,
                "restore word with metadata");
            var grammar = points.Entries.Last();
            book.Edit(grammar, 1, "复习敬语");
            var edited = book.Browse(true,0,new("敬语",1)).Entries.Single();
            var recover = book.Delete(edited);
            Assert(book.Browse(true,0).Grammar == 1, "delete grammar");
            recover();
            Assert(book.Examples(edited).SequenceEqual(contexts), "grammar restore");
            Console.WriteLine("PASS v1 migration rollback, v2 notes, search, sort, filters, stale edits, cascade and undo");
            for (int i = 0; i < StudyBook.PageSize; ++i)
                book.Save(Bookmark.For(a, w with { Lemma = $"word{i}" }));
            Assert(book.Browse(false, 1).Entries.Count == 3 &&
                book.Browse(false, 0).Entries.Count == StudyBook.PageSize, "page boundaries");
            Assert(book.Lookup([retry])[0] == BookmarkState.Saved, "retry with apostrophe");
            cmd.CommandText = "PRAGMA user_version=3";
            cmd.ExecuteNonQuery();
            try { book.Save(first); throw new Exception("newer database accepted"); }
            catch (InvalidDataException) { }
            Console.WriteLine("PASS SQLite word and grammar bookmarks, concurrency, examples, reopen, rollback, retry, version guard");
        }
        finally { folder.Delete(true); }
    }
}
