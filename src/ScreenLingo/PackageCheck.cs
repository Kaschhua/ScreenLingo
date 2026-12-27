using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using ScreenLingo.Desktop;
using ScreenLingo.Engine;
using ScreenLingo.Study;
using ScreenLingo.Views;

namespace ScreenLingo;

// Run from the unpacked EXE. Never open the user's preferences, register hotkeys or contact a service.
internal static class PackageCheck
{
    internal static int Run()
    {
        int stage = 10;
        try
        {
            if (RuntimeInformation.ProcessArchitecture != Architecture.X64) return stage;
            stage = 11;
            // Closing the first probe must not shut down WPF before the other windows are constructed.
            Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var prompt = new ServicePrompt("", "light", false);
            if (prompt.Icon == null || SettingsWindow.SampleImage("ja").Length < 300) return stage;
            prompt.Close();

            stage = 12;
            var glass = NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory, "GlassBackdrop.dll"));
            try
            {
                foreach (string name in new[] { "CreateGlass", "DestroyGlass", "PlaceGlassClipped", "GlassVisible", "HideGlass" })
                    NativeLibrary.GetExport(glass, name);
            }
            finally { NativeLibrary.Free(glass); }

            stage = 13;
            var folder = Directory.CreateTempSubdirectory("ScreenLingo-Check-");
            try
            {
                var root = Directory.CreateDirectory(Path.Combine(folder.FullName, "译读 Test")).FullName;
                string db = Path.Combine(root, "study.db");
                var sentence = new Translation("Hello!", "你好！", "en");
                var book = new StudyBook(db);
                book.Save(Bookmark.For(sentence, new Word("Hello", "hello", "", "感叹词", "你好")));
                var entries = new StudyBook(db).Browse(false, 0).Entries;
                if (entries.Count != 1 || entries[0].Name != "hello") return stage;

                stage = 14;
                var config = new PreferenceStore(Path.Combine(root, "preferences-v2.json"));
                var fresh = config.Load(out var warning);
                if (warning != null || fresh.Active != null) return stage;
                var api = ApiProfile.New() with { BaseUrl = "https://example.invalid/v1", Model = "vision" };
                config.Save(fresh.Select(api) with { Theme = "dark", Reading = new("测试背景", true) });
                var saved = config.Load(out warning);
                if (warning != null || saved.Active?.Model != "vision" || saved.Theme != "dark" ||
                    saved.Reading != new ReadingBackground("测试背景", true) ||
                    saved.ServiceProblem(_ => false) == null || saved.ServiceProblem(_ => true) != null) return stage;

                stage = 15;
                // Never show or activate these windows. No hotkeys, user book, credentials or model calls.
                var main = new MainWindow(null, null);
                main.LessonContent.Book = book;
                var settings = new SettingsWindow(saved, (_, _, _) => null, _ => false);
                if (main.Icon == null || main.Go == null || settings.Api.IsChecked != true ||
                    settings.ServiceTab.IsChecked != true || settings.Model.Text != "vision") return stage;
                settings.Close();
                main.Close();

                stage = 16;
                var sample = new Translation("静かでした。", "当时很安静。", "ja");
                book.Save(Bookmark.For(sample, new GrammarPoint("でした", "でした", "过去式",
                    "雨でした。", "当时在下雨。")));
                var archive = book.Snapshot();
                if (archive.Items.Count != 2 || book.Backups().Length == 0) return stage;
                string backup = Path.Combine(root, "迁移 备份.json");
                StudyBook.SaveJson(backup, archive);
                var restored = new StudyBook(Path.Combine(root, "迁移", "study.db"));
                var recovery = restored.Import(ImportPlan.Create(restored.Snapshot(), BookArchive.Load(backup), false, false));
                if (!restored.Snapshot().SameData(archive) || BookArchive.Load(recovery).Items.Count != 0) return stage;
            }
            finally { folder.Delete(true); }
            return 0;
        }
        catch (Exception) { return stage; }
    }
}
