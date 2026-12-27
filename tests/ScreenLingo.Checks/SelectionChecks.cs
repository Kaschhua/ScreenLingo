using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ScreenLingo.Capture;
using ScreenLingo.Desktop;
using ScreenLingo.Engine;

namespace ScreenLingo.Checks;

internal static partial class Program
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint SendMessage(nint hwnd, uint msg, nint wParam, nint lParam);

    // Exercise the actual picker and capture path over local color and stripe markers.
    private static void SelectionDesktop()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var target = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            Topmost = true, ShowInTaskbar = false, Width = 320, Height = 220, Background = Brushes.Red,
            WindowStartupLocation = WindowStartupLocation.CenterScreen };
        var store = new PreferenceStore(Path.Combine(Directory.CreateDirectory("artifacts/checks").FullName,
            "selection-test.json"));
        store.Save(new Preferences { SelectShortcut = "Ctrl+Alt+Shift+F8", TranslateShortcut = "Ctrl+Alt+Shift+F9",
            Topmost = false });
        var engine = new FakeEngine();
        var session = new ReadingSession(engine);
        var owner = new MainWindow(session, store, previewMist:true) { CheckService = _ => null };
        owner.LessonContent.Book = new Study.StudyBook(Path.Combine("artifacts","checks","mist-test.db"));
        Exception? error = null;
        using var timeout = new Timer(_ => Environment.Exit(2), null, 65000, Timeout.Infinite);
        target.Loaded += async (_, _) =>
        {
            try
            {
                owner.Show();
                var secondary = WindowPlacement.Displays().FirstOrDefault(d => d.Device != WindowPlacement.Capture(target)?.Device);
                if (secondary.Device != null)
                    WindowPlacement.Restore(owner, new SavedPlacement(secondary.Device, 30, 40, 425, 595, false));
                await Task.Delay(300);
                Assert(owner.GlassVisible && store.Load(out _).Theme != "glass", "preview does not overwrite saved style");
                Assert(owner.FixArea.IsChecked == false && !owner.Notice.IsVisible, "initial free mode and keys");
                var point = target.PointToScreen(new Point(40,40));
                const int pick = 0x77, run = 0x78;
                void Trigger(int key)
                {
                    if (key == 0) owner.Go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    else Assert(PostMessage(new WindowInteropHelper(owner).Handle, 0x0312,
                        0x5000 + 256 * 7 + key, (key << 16) | 7), "local hotkey message");
                }

                async Task Select(int width, int height, int key = 0, bool cancel = false)
                {
                    var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
                    bool opened = false;
                    timer.Tick += (_, _) =>
                    {
                        var picker = app.Windows.OfType<RegionPicker>().FirstOrDefault(p =>
                            p.IsLoaded && p.InputHitTest(p.PointFromScreen(point)) != null);
                        if (picker == null) return;
                        timer.Stop();
                        opened = true;
                        if (cancel) { picker.Close(); return; }
                        var end = picker.PointFromScreen(new Point(point.X+width, point.Y+height));
                        picker.BeginDrag(picker.PointFromScreen(point));
                        picker.UpdateDrag(end);
                        picker.CompleteDrag(end);
                    };
                    timer.Start();
                    Trigger(key);
                    for (int i = 0; !opened && i < 40; i++) await Task.Delay(40);
                    timer.Stop();
                    Assert(opened, "expected a new picker for every free selection");
                }
                async Task Captured(int count, int width, int height)
                {
                    for (int i = 0; engine.Requests < count && i < 50; i++) await Task.Delay(40);
                    Assert(engine.Requests == count && engine.LastImage != null, "exactly one capture " + count);
                    using var input = new MemoryStream(engine.LastImage!);
                    var image = BitmapFrame.Create(input);
                    Assert(image.PixelWidth == width && image.PixelHeight == height &&
                        Pixels(engine.LastImage!).All(p => p == 0xff0000), "correct clean region " + count);
                }
                // A passive probe must not hide the actual app and change the z-order it is checking.
                var probe = new Window();
                async Task Frame(bool visible)
                {
                    await Task.Delay(220);
                    var frames = PresentationSource.CurrentSources.OfType<HwndSource>()
                        .Where(s => s.RootVisual is DrawingVisual).ToArray();
                    Assert(frames.Any(x => IsWindowVisible(x.Handle)) == visible, "frame window visibility");
                    var around = new Region((int)point.X-18, (int)point.Y-18, 136, 116);
                    int painted = 0;
                    for (int i=0; i<6; i++)
                    {
                        var pixels = Pixels(await ScreenCapture.GrabAsync(probe, around, CancellationToken.None));
                        painted = pixels.Count(p => p != 0xff0000);
                        if ((painted > 0) == visible) break;
                        await Task.Delay(80);
                    }
                    Assert((painted > 0) == visible, $"frame pixels after request {engine.Requests}, expected visible={visible}, count={painted}");
                }

                await Select(62,42);
                await Captured(1,62,42);
                await Select(78,54,run);
                await Captured(2,78,54);
                await Select(0,0,cancel:true);
                Assert(engine.Requests == 2 && session.Result == Sample && !owner.ToggleFrame.IsVisible &&
                    owner.GoLabel.Text == "框选并翻译", "cancel free selection keeps result");
                await Frame(false);
                Console.WriteLine("PASS free button and translation hotkey select afresh, cancellation and no border");

                var toggle = (System.Windows.Automation.Provider.IToggleProvider)
                    System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(owner.FixArea)!;
                toggle.Toggle();
                Assert(owner.FixArea.IsChecked == true && owner.GoLabel.Text == "选择固定区域", "no adoption of free coordinates");
                await Select(100,80,pick);
                Assert(engine.Requests == 2 && owner.AreaText.Text.Contains("100 × 80"), "fixed pick only");
                await Frame(true);
                Trigger(0);
                await Captured(3,100,80);
                const int repeats = 20;
                for (int i=2; i<=repeats; i++)
                {
                    await Task.Delay(380);
                    Trigger(i % 2 == 0 ? run : 0);
                    await Captured(2+i,100,80);
                }
                Console.WriteLine("PASS 20 fixed captures with exact clean pixels, alternating button and WM_HOTKEY");
                await Frame(true);
                toggle.Toggle();
                Assert(!owner.AreaDetails.IsVisible && owner.GoLabel.Text == "框选并翻译", "switch hides fixed tools");
                await Frame(false);
                await Select(45,36,pick);
                await Captured(3+repeats,45,36);
                await Frame(false);
                toggle.Toggle();
                Assert(owner.AreaDetails.IsVisible && owner.GoLabel.Text == "翻译固定区域", "switch restores fixed tools");
                await Frame(true);
                Trigger(0);
                await Captured(4+repeats,100,80);
                Assert(owner.AreaText.Text.Contains("100 × 80"), "free selection leaves fixed coordinates intact");
                owner.ToggleFrame.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                owner.FixArea.IsChecked = false;
                owner.FixArea.IsChecked = true;
                await Frame(false);
                Assert(owner.ToggleFrame.Content.Equals("显示边框"), "keep manual hide across modes");
                Console.WriteLine("PASS fixed reuse, temporary selections, restore original frame and manual hide");
                if (WindowPlacement.Capture(target) is { } sameDisplay)
                {
                    WindowPlacement.Restore(owner, sameDisplay with { Width = 425, Height = 595 });
                    await Task.Delay(400);
                    await Select(100,80,pick);
                    await Frame(true);
                    Trigger(0);
                    await Captured(5+repeats,100,80);
                    await Frame(true);
                    Console.WriteLine("PASS same-screen frame before and after capture");
                    var settings = store.Load(out _) with { FixedSelection = true };
                    foreach (var style in new[] { "focus", "bookmark", "badge", "star" })
                    {
                        Assert(owner.Commit(settings with { FrameStyle = style }, null, false) == null, "change frame style");
                        await Frame(true);
                        toggle.Toggle();
                        await Frame(false);
                        toggle.Toggle();
                        await Frame(true);
                    }
                    Assert(engine.Requests == 5+repeats, "toggling a frame never translates");
                    Console.WriteLine("PASS switch hides and restores all four frame styles without new requests");
                }
                owner.FixArea.IsChecked = false;
                await CheckOverlap(owner, target, probe, store);
                await CheckMist(owner, target, probe, engine, session);
                owner.FixArea.IsChecked = true;
                probe.Close();
                owner.Close();
                var nextSession = new ReadingSession(new FakeEngine());
                var restored = new MainWindow(nextSession, store);
                restored.LessonContent.Book = owner.LessonContent.Book;
                restored.Show();
                await Task.Delay(200);
                Assert(restored.FixArea.IsChecked == true && !restored.ToggleFrame.IsVisible &&
                    restored.GoLabel.Text == "选择固定区域" && restored.Landscape.Visibility == Visibility.Collapsed &&
                    restored.Compact.IsChecked == true && restored.CompactSlot.IsVisible &&
                    store.Load(out _) is { Theme:"glass", CompactMode:true, MistTransparency:80, MistSoftness:75 },
                    "restart keeps mode and appearance only");
                void CheckToolbar()
                {
                    Assert(!restored.Scroll.IsVisible && !restored.WelcomeCard.IsVisible && !restored.FooterCard.IsVisible &&
                        Math.Abs(restored.ActualHeight - restored.ToolCard.ActualHeight - restored.TitleBar.ActualHeight) < 2,
                        $"toolbar only, actual {restored.ActualHeight} tool {restored.ToolCard.ActualHeight}, " +
                        $"bounds {restored.MinHeight}/{restored.MaxHeight}");
                }
                CheckToolbar();
                restored.Notice.Text = "模拟热键注册失败提示";
                restored.Notice.Visibility = Visibility.Visible;
                await Task.Delay(120);
                CheckToolbar();
                restored.Notice.Visibility = Visibility.Collapsed;
                await Task.Delay(120);
                CheckToolbar();
                double fullHeight = store.Load(out _).Placement!.Height;
                Assert(fullHeight >= 479, "retain reading window height in preferences");
                restored.OpenBook.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(250);
                Assert(restored.ActualHeight >= fullHeight-2 && restored.Library.Close(), "library restores reading height");
                await Task.Delay(200);
                CheckToolbar();
                restored.Compact.IsChecked = false;
                await Task.Delay(200);
                Assert(restored.WelcomeCard.IsVisible && restored.FooterCard.IsVisible && restored.GlassVisible &&
                    Math.Abs(restored.ActualHeight-fullHeight)<2, "full glass returns at saved height");
                restored.Compact.IsChecked = true;
                await Task.Delay(200);
                CheckToolbar();
                restored.Quick.IsChecked = true;
                await nextSession.TranslateAsync([1],DateTime.Now);
                await Task.Delay(480);
                Assert(restored.ResultPanel.IsVisible && !restored.FooterCard.IsVisible &&
                    Math.Abs(restored.Scroll.ViewportHeight-restored.ResultPanel.ActualHeight-6)<3 &&
                    restored.ActualHeight < fullHeight-10 && restored.Scroll.ViewportHeight>40,
                    $"fit short result {restored.ActualHeight} vs {fullHeight}, view {restored.Scroll.ViewportHeight}, extent {restored.Scroll.ExtentHeight}");
                double shortHeight = restored.ActualHeight;
                restored.Study.IsChecked = true;
                await Task.Delay(480);
                Assert(restored.ActualHeight > shortHeight+50, "grow for single-sentence lesson");
                restored.Quick.IsChecked = true;
                await Task.Delay(480);
                Assert(Math.Abs(restored.ActualHeight-shortHeight)<3, "shrink on return to quick mode");
                nextSession.Clear();
                await Task.Delay(200);
                CheckToolbar();
                Console.WriteLine("PASS toolbar-only startup, book, compact toggle and result height recovery");
                restored.FixArea.IsChecked = false;
                restored.Close();
                Assert(!store.Load(out _).FixedSelection, "free preference persisted");
                Console.WriteLine("PASS remember selection mode without screen coordinates");
            }
            catch (Exception ex) { error = ex; }
            finally { app.Shutdown(); }
        };
        app.Run(target);
        if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    private static async Task CheckMist(MainWindow owner, Window target, Window probe, FakeEngine engine, ReadingSession session)
    {
        var display = WindowPlacement.Capture(owner)!;
        WindowPlacement.Restore(owner,display with { Left=30, Top=45, Width=410, Height=490 });
        var pattern = new Canvas { Background = Brushes.Black };
        for (int x=0;x<320;x+=6)
        {
            var stripe = new Border { Background=Brushes.White, Width=3, Height=220 };
            Canvas.SetLeft(stripe,x);
            pattern.Children.Add(stripe);
        }
        target.Content = pattern;
        var pairs = ModelOutput.ParseTranslation(PairsJson);
        engine.Translate = () => Task.FromResult(pairs);
        engine.Explain = () => Task.FromResult(ModelOutput.ParseLesson(NotesJson, pairs));
        await session.TranslateAsync([1],DateTime.Now);
        owner.Study.IsChecked = true;
        await Task.Delay(350);
        async Task AlignStripes()
        {
            var origin = owner.Scroll.PointToScreen(new Point(0,0));
            Assert(SetWindowPos(new WindowInteropHelper(target).Handle,0,(int)origin.X-10,(int)origin.Y-10,0,0,0x15),
                "align stripes without covering the reader");
            await Task.Delay(200);
        }
        await AlignStripes();
        async Task<int> Range(FrameworkElement element, int x, int y, int width, bool exclude=false)
        {
            var pt=element.PointToScreen(new Point(x,y));
            var local=target.PointFromScreen(pt);
            Assert(local.X>=0 && local.X+width<target.ActualWidth && local.Y>=0 && local.Y+2<target.ActualHeight,
                "only sample the test window");
            var area=new Region((int)pt.X,(int)pt.Y,width,2);
            var pixels=Pixels(await ScreenCapture.GrabAsync(exclude ? owner : probe,area,CancellationToken.None));
            return pixels.Max(p=>p&255)-pixels.Min(p=>p&255);
        }
        var first=(Border)owner.SentenceRows.Children[0];
        var second=(Border)owner.SentenceRows.Children[1];
        Assert(await Range(first,3,35,10)<35, "blurred stripe pattern under the first card");
        Assert(await Range(second,10,-5,36)<35, "continuous glass between sentence cards");
        Assert(await Range(first,3,35,20,true)>220, "screenshot excludes the blur itself");
        await Task.Delay(180);
        var lesson=(Views.LessonView)first.Child;
        lesson.SentenceToggle.IsChecked=true;
        await Task.Delay(280);
        owner.Scroll.ScrollToVerticalOffset(60);
        await Task.Delay(200);
        Assert(owner.Scroll.VerticalOffset>40 && await Range(owner.Scroll,3,24,10)<35, "clipped expanded card remains blurred");
        lesson.SentenceToggle.IsChecked=false;
        owner.Scroll.ScrollToTop();
        await Task.Delay(250);
        Assert(await Range(second,10,-5,36)<35, "continuous glass after collapse");
        owner.OpenBook.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(!owner.GlassVisible && owner.Library.Close(), "hide material inside the study book");
        await Task.Delay(220);
        Assert(owner.GlassVisible && await Range(first,3,35,10)<35, "restore glass on return");
        owner.Compact.IsChecked = true;
        await Task.Delay(250);
        await AlignStripes();
        Assert(owner.Settings.IsVisible && owner.OpenBook.IsVisible && !owner.BrandRow.IsVisible &&
            owner.GlassVisible && await Range(first,3,35,10)<35 && await Range(second,10,-5,36)>220 &&
            await Range(first,3,35,10,true)>220,
            "compact glass realigns with reading controls and stays out of capture");
        var gap = second.PointToScreen(new Point(12,-5));
        Assert(WindowFromPoint(((long)(int)gap.Y << 32) | (uint)(int)gap.X) == new WindowInteropHelper(target).Handle,
            "glass gap passes pointer to the stripe window");
        double top = owner.Top, folded = owner.ActualHeight;
        lesson.SentenceToggle.IsChecked = true;
        await Task.Delay(520);
        double limit = WindowPlacement.RemainingHeight(owner);
        Assert(owner.ActualHeight > Math.Min(folded+30,limit-2) && Math.Abs(owner.Top-top)<1 &&
            owner.ActualHeight <= limit+1 && (owner.Scroll.ScrollableHeight < 2 || owner.ActualHeight >= limit-2),
            $"expand from {folded} to {owner.ActualHeight}, cap {limit}, scroll {owner.Scroll.ScrollableHeight}");
        lesson.SentenceToggle.IsChecked = false;
        await Task.Delay(520);
        Assert(Math.Abs(owner.ActualHeight-folded)<3, $"shrink to {folded}, got {owner.ActualHeight}");
        owner.Top += limit-350;
        await Task.Delay(360);
        Assert(Math.Abs(owner.ActualHeight-350)<3 && owner.Scroll.ScrollableHeight>0, $"bottom cap {owner.ActualHeight}");
        owner.Top = top;
        for (int i=0; i<30 && Math.Abs(owner.ActualHeight-folded)>=3; i++) await Task.Delay(50);
        await Task.Delay(120);
        Assert(Math.Abs(owner.ActualHeight-folded)<3,
            $"recover after dragging upward: expected {folded}, got {owner.ActualHeight}, top {owner.Top}/{top}, available {WindowPlacement.RemainingHeight(owner)}, scroll {owner.Scroll.ScrollableHeight}");
        owner.Width = 610;
        await Task.Delay(450);
        Assert(owner.ActualWidth > 600 && owner.ActualHeight <= folded+3 &&
            Math.Abs(owner.Top-top)<1, "manual width changes preserve toolbar anchor");
        Console.WriteLine("PASS full glass, click-through gaps, compact growth, collapse, screen cap and recovery");
    }

    private static async Task CheckOverlap(MainWindow owner, Window target, Window probe, PreferenceStore store)
    {
        var top = target.PointToScreen(new Point(0,0));
        var hwnd = new WindowInteropHelper(owner).Handle;
        owner.Topmost = true;
        int Hit(double x, double y)
        {
            var p = owner.PointToScreen(new Point(x,y));
            return (int)SendMessage(hwnd,0x84,0,(nint)(((int)p.Y << 16) | ((int)p.X & 0xffff)));
        }
        int CenterHit(FrameworkElement control)
        {
            var point = control.TranslatePoint(new Point(control.ActualWidth/2,control.ActualHeight/2), owner);
            return Hit(point.X,point.Y);
        }
        // The old fixed point (80,17) now falls on the reading context button.
        Assert(CenterHit(owner.Compact) == 1 && CenterHit(owner.ReadingButton) == 1 &&
            Hit(owner.ActualWidth-25,17) == 1, "compact, reading context and close buttons");
        Assert(CenterHit(owner.WindowLabel) == 2 && Hit(1,60) == 10, "draggable caption and resize border");
        Console.WriteLine("PASS native caption, resize and client hit testing");
        Assert(SetWindowPos(hwnd, -1, (int)top.X, (int)top.Y, 0, 0, 0x11), "align translated panel with marker");
        await Task.Delay(200);
        var pt = target.PointToScreen(new Point(30,34));
        var area = new Region((int)pt.X,(int)pt.Y,175,112);
        var xy = ((long)(area.Y+10) << 32) | (uint)(area.X+10);
        foreach (bool floating in new[] {false,true})
        {
            _ = owner.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                var dialog = Application.Current.Windows.OfType<Views.SettingsWindow>().Single();
                dialog.ViewTab.IsChecked = true;
                (floating ? dialog.GlassStyle : dialog.LightStyle).IsChecked = true;
                dialog.Transparency.Value = 80;
                dialog.Softness.Value = 75;
                dialog.Save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            });
            owner.Settings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(owner.Landscape.IsVisible == !floating, "live appearance switch");
            await Task.Delay(180);
            Assert(owner.GlassVisible == floating, "native layer follows appearance");
            Assert(WindowFromPoint(xy) == hwnd, "reader really covers marker");
            var before = Pixels(await ScreenCapture.GrabAsync(probe,area,CancellationToken.None));
            Assert(before.Any(p => p != 0xff0000), "reader visible before exclusion");
            var captured = Pixels(await ScreenCapture.GrabAsync(owner,area,CancellationToken.None));
            Assert(captured.All(p => p == 0xff0000) && owner.IsVisible, "every pixel belongs to marker");
            await Task.Delay(150);
            Assert(WindowFromPoint(xy) == hwnd, $"reader returns above marker, floating={floating}");
            Assert(owner.GlassVisible == floating, $"material restored after capture, floating={floating}");
        }
        // Verify actual desktop composition, not just the brushes in the visual tree.
        var gap = owner.Scroll.PointToScreen(new Point(30,4));
        Assert(SetWindowPos(new WindowInteropHelper(target).Handle,0,(int)gap.X-25,(int)gap.Y-25,0,0,0x15),
            "position marker behind toolbar boundary");
        await Task.Delay(200);
        var gapArea = new Region((int)gap.X,(int)gap.Y,60,3);
        Assert(Pixels(await ScreenCapture.GrabAsync(probe,gapArea,CancellationToken.None)).All(p=>p != 0xff0000),
            "full glass covers the area below the toolbar");
        var toolbar = gapArea with { Y = gapArea.Y - 18 };
        Assert(Pixels(await ScreenCapture.GrabAsync(probe,toolbar,CancellationToken.None)).Any(p=>p != 0xff0000),
            "visible toolbar above reading area");
        Console.WriteLine("PASS live settings and continuous glass over the marker");
        using var cancel = new CancellationTokenSource();
        var pending = ScreenCapture.GrabAsync(owner,toolbar,cancel.Token);
        cancel.Cancel();
        try { await pending; throw new Exception("capture cancellation ignored"); }
        catch (OperationCanceledException) { Assert(owner.IsVisible, "restore after cancellation"); }
        Console.WriteLine("PASS actual overlap in both reading styles, exact clean pixels, restoration and cancellation");
    }
}
