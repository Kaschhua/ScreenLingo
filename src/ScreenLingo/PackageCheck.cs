using System;
using System.IO;
using System.Runtime.InteropServices;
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
                string db = Path.Combine(folder.FullName, "study.db");
                var sentence = new Translation("Hello!", "你好！", "en");
                new StudyBook(db).Save(Bookmark.For(sentence, new Word("Hello", "hello", "", "感叹词", "你好")));
                var entries = new StudyBook(db).Browse(false, 0).Entries;
                if (entries.Count != 1 || entries[0].Name != "hello") return stage;
            }
            finally { folder.Delete(true); }
            return 0;
        }
        catch (Exception) { return stage; }
    }
}
