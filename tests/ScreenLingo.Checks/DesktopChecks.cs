using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using ScreenLingo.Desktop;
using ScreenLingo.Capture;
using ScreenLingo.Engine;
using ScreenLingo.Views;

namespace ScreenLingo.Checks;

internal static partial class Program
{
    [DllImport("user32.dll")]
    private static extern bool PostMessage(nint handle, uint message, nint wp, nint lp);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    private static void CheckConnection()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var dialog = new SettingsWindow(new Preferences { Language = "ja" }, (_,_,_) => null, _ => false);
        app.Startup += async (_,_) =>
        {
            dialog.Test.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            while (!dialog.Save.IsEnabled) await Task.Delay(100);
            app.Shutdown();
        };
        app.Run();
        Console.WriteLine(dialog.TestMessage.Text);
        Assert(dialog.TestMessage.Text.StartsWith("测试成功"), "Codex sample connection");
    }

    private static async Task VerifyDesktopAsync(MainWindow owner, Window reader, Preferences initial,
        PreferenceStore store, FakeEngine engine)
    {
        var ownerHandle = new WindowInteropHelper(owner).Handle;
        var readerHandle = new WindowInteropHelper(reader).Handle;
        Assert(owner.Notice.Visibility == Visibility.Collapsed, "hotkey registration");
        using (var competing = new GlobalHotkeys(readerHandle, () => {}, () => {}))
        {
            Assert(!competing.TryApply(initial.SelectShortcut,initial.TranslateShortcut,out _)
                && competing.ActiveSelect == "" && competing.ActiveTranslate == "", "actual global registration");
        }
        var screens = WindowPlacement.Displays();
        var screen = screens.FirstOrDefault(s => s.Device != WindowPlacement.Capture(reader)?.Device);
        Console.WriteLine($"Displays: {screens.Count}; scales: " + string.Join(", ", screens.Select(s => s.Scale)));
        if (screen.Device == null) screen = screens.First();
        var placement = new SavedPlacement(screen.Device, 25,35,428,560,false);
        WindowPlacement.Restore(owner, placement);
        await Task.Delay(400);
        Assert(WindowPlacement.Capture(owner)?.Device == screen.Device, "monitor move");
        bool activated = reader.Activate();
        if (GetForegroundWindow() != readerHandle)
        {
            // Windows can deny activation when the test runner starts in the background.
            // Let a real click establish focus. Never synthesize keyboard or mouse input.
            var original = reader.Content;
            reader.Content = new TextBlock {
                Text = "译读 · 双屏焦点测试\n\n请点击此处一次\n随后请等待测试结束",
                Background = System.Windows.Media.Brushes.White,
                Padding = new Thickness(14), TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            for (int i = 0; i < 300 && GetForegroundWindow() != readerHandle; i++) await Task.Delay(50);
            reader.Content = original;
            await Task.Delay(250);
        }
        bool hasFocus = GetForegroundWindow() == readerHandle;
        if (!hasFocus)
            Console.WriteLine($"INCOMPLETE Windows did not activate the test reader (Activate={activated}). Continuing independent checks.");
        // Deliver an app-local WM_HOTKEY, without synthesizing system keyboard events.
        const int f8 = 0x77, f9 = 0x78, mods = 7;
        var pt = reader.PointToScreen(new Point(60,45));
        bool picked = false;
        var drag = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        drag.Tick += (_, _) =>
        {
            var overlay = Application.Current.Windows.OfType<RegionPicker>()
                .FirstOrDefault(p => p.IsLoaded && p.InputHitTest(p.PointFromScreen(pt)) != null);
            if (overlay == null) return;
            drag.Stop();
            var end = overlay.PointFromScreen(new Point(pt.X + 100, pt.Y + 80));
            overlay.BeginDrag(overlay.PointFromScreen(pt));
            overlay.UpdateDrag(end);
            overlay.CompleteDrag(end);
            picked = true;
        };
        drag.Start();
        Assert(PostMessage(ownerHandle,0x0312,0x5000 + 256 * mods + f8, (f8 << 16) | mods), "post pick WM_HOTKEY");
        for(int i = 0; i < 30 && !picked; i++) await Task.Delay(50);
        await Task.Delay(150);
        Assert(picked && owner.AreaText.Text.Contains("100 × 80") && engine.Requests == 1, "global selection");
        if (hasFocus) Assert(GetForegroundWindow() == readerHandle, "focus after global select");
        await CheckFrameToggle(owner, reader, new Region((int)pt.X,(int)pt.Y,100,80), engine, hasFocus);
        Console.WriteLine("PASS global selection across displays");
        int activations = 0;
        void OnActivate(object? sender, EventArgs args) => activations++;
        owner.Activated += OnActivate;
        Assert(PostMessage(ownerHandle,0x0312,0x5000 + 256 * mods + f9, (f9 << 16) | mods), "post WM_HOTKEY");
        for(int i = 0; i < 40 && engine.Requests < 2; i++) await Task.Delay(50);
        Assert(engine.Requests == 2 && engine.Explanations == 2, "WM_HOTKEY dispatched exactly once");
        owner.Activated -= OnActivate;
        var foreground = GetForegroundWindow();
        Assert(activations == 0 && foreground != ownerHandle, $"translation activated the panel {activations} time(s)");
        if (hasFocus) Assert(foreground == readerHandle, "focus moved outside the test reader and panel");
        Console.WriteLine("PASS registered hotkeys, competing bind and single dispatch");

        _ = owner.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            var dialog = Application.Current.Windows.OfType<SettingsWindow>().Single();
            dialog.LearningTab.IsChecked = true;
            dialog.HasBasics.IsChecked = true;
            dialog.ViewTab.IsChecked = true;
            dialog.GlassStyle.IsChecked = true;
            dialog.Transparency.Value = 70;
            dialog.Softness.Value = 85;
            dialog.ProtectText.IsChecked = true;
            dialog.FrameChoices.Children.OfType<RadioButton>().Single(b => b.Tag.Equals("badge")).IsChecked = true;
            dialog.SizeSlider.Value = 22;
            dialog.Save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        });
        owner.Settings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(owner.Chinese.FontSize == 22 && owner.NotesPane.IsVisible,"apply UI settings");
        Assert(owner.LessonContent.BasicGrammarExpander.Visibility == Visibility.Visible
            && engine.Requests == 2 && engine.Explanations == 2, "preferences immediately regroup without HTTP");
        owner.Topmost = false;
        owner.LessonContent.ShowReadings.IsChecked = false;
        owner.Close();
        var saved = store.Load(out var warning);
        Assert(warning == null && saved.Placement != null && saved.FixedSelection && saved.Study && saved.HasBasics && !saved.Topmost
            && !saved.ShowReadings && saved.Theme == "glass" && saved.FrameStyle == "badge"
            && saved.MistTransparency == 70 && saved.MistSoftness == 85 && saved.MistContrast, "saved preferences");
        var nextEngine = new FakeEngine();
        var nextSession = new ReadingSession(nextEngine);
        var next = new MainWindow(nextSession, store);
        var tempBook = System.IO.Directory.CreateTempSubdirectory("ScreenLingo-check-");
        next.LessonContent.Book = new Study.StudyBook(System.IO.Path.Combine(tempBook.FullName,"study.db"));
        next.LessonContent.Book.Save(Study.Bookmark.For(Sample, Details.Words[1]));
        next.Show();
        await Task.Delay(300);
        var restored = WindowPlacement.Capture(next);
        Assert(restored != null && restored.Device == saved.Placement!.Device
            && Math.Abs(restored.Width - saved.Placement.Width) < 2 && Math.Abs(restored.Height - saved.Placement.Height) < 2
            && Math.Abs(restored.Left - saved.Placement.Left) < 2 && Math.Abs(restored.Top - saved.Placement.Top) < 2,
            "restore monitor and bounds");
        Assert(next.FixArea.IsChecked == true && !next.ToggleFrame.IsVisible && next.Study.IsChecked == true && next.LessonContent.ShowReadings.IsChecked == false && !next.Topmost
            && next.Chinese.FontSize == 22 && !next.Reselect.IsVisible
            && next.Notice.Visibility == Visibility.Collapsed, "restore UI without screen area, re-register keys");
        await nextSession.TranslateAsync([1], DateTime.Now);
        Assert(nextEngine.LastLevel == true && nextEngine.Requests == 1 && nextEngine.Explanations == 1
            && next.LessonContent.BasicWordExpander.Visibility == Visibility.Visible, "reopened level used for next request");
        await CheckFrameAtEdge(next, reader, nextEngine, saved);
        await CheckParagraphDesktop(next, nextSession, nextEngine);
        next.Close();
        tempBook.Delete(true);
        Console.WriteLine("PASS settings dialog, placement after reopen, preferences and hotkey release");
        Assert(hasFocus, "Reader focus not verified. Run --desktop from an interactive foreground terminal.");
        Console.WriteLine("PASS reader focus after selection and translation");
    }

    private static void CheckVault()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var window = new MainWindow(new ReadingSession(new FakeEngine()));
        var first = ApiProfile.New() with { BaseUrl="https://" + Guid.NewGuid().ToString("N") + ".invalid/v1", Model="vision" };
        var second = ApiProfile.New() with { BaseUrl=first.BaseUrl, Model="vision" };
        var a = new Preferences().Select(first);
        var b = a.Select(second);
        var keyA = first.CredentialTarget;
        var keyB = second.CredentialTarget;
        Assert(!ApiCredential.Exists(keyA) && !ApiCredential.Exists(keyB), "test targets must be unused");
        try
        {
            Assert(window.Commit(a, "non-secret-fixture-a", false) == null, "save first test key");
            var unsafeName = a.Select(first with { Name = "profile-non-secret-fixture-a" });
            Assert(window.Commit(unsafeName, null, false)?.Contains("密钥") == true, "stored key excluded from plaintext profile");
            Assert(window.Commit(b, null, false) != null, "reject missing key at new base URL");
            Assert(window.Commit(b, "non-secret-fixture-b", false) == null, "save second test key");
            Assert(ApiCredential.Read(keyA) == "non-secret-fixture-a" && ApiCredential.Read(keyB) == "non-secret-fixture-b",
                "independent saved credentials");
            Assert(window.Commit(b with { Provider=first.Provider }, null, true) == null && window.ProviderLabel.Text == "Codex CLI"
                && ApiCredential.Read(keyA) == null && ApiCredential.Read(keyB) == "non-secret-fixture-b",
                "forget selected address only");
        }
        finally
        {
            try { ApiCredential.Delete(keyA); }
            finally { ApiCredential.Delete(keyB); }
            window.Close();
            app.Shutdown();
        }
        Assert(!ApiCredential.Exists(keyA) && !ApiCredential.Exists(keyB), "test credential cleanup");
        Console.WriteLine("PASS Windows credential isolation, missing credential, scoped removal and CLI switch");
    }
}
