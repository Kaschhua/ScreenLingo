using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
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

namespace ScreenLingo.Checks;

internal static partial class Program
{
    private static void CheckFrameBounds()
    {
        var monitor = new Region(-1920,-200,1920,1080);
        Assert(RegionFrame.BoundsFor(new Region(-900,12,100,88),monitor,1.5) == new Region(-948,-36,196,184),
            "frame on negative desktop");
        Assert(RegionFrame.BoundsFor(monitor,monitor,1) == monitor, "fullscreen frame stays on display");
        Assert(RegionFrame.BoundsFor(new Region(-1,-200,1,1),monitor,1) == new Region(-33,-200,33,33),
            "tiny edge bounds");
    }

    [DllImport("user32.dll")] private static extern nint WindowFromPoint(long xy);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after,
        int x, int y, int width, int height, uint flags);

    private static int[] Pixels(byte[] png)
    {
        using var stream = new MemoryStream(png);
        var frame = BitmapFrame.Create(stream);
        var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var pixels = new int[frame.PixelWidth * frame.PixelHeight];
        converted.CopyPixels(pixels, frame.PixelWidth * 4, 0);
        for (int i=0; i<pixels.Length; i++) pixels[i] &= 0xffffff;
        return pixels;
    }

    private static async Task CheckFrameToggle(MainWindow owner, Window reader, Region area, FakeEngine engine, bool checkFocus)
    {
        var handle = new WindowInteropHelper(reader).Handle;
        int calls = engine.Requests;
        var bounds = new Region(area.X-17,area.Y-17,area.Width+34,area.Height+34);
        async Task CheckPixels(bool visible)
        {
            await Task.Delay(120);
            var pixels = Pixels(await ScreenCapture.GrabAsync(owner, bounds, CancellationToken.None));
            int width = bounds.Width;
            int painted = Array.FindIndex(pixels, p => p != 0xff0000);
            Assert(visible ? painted >= 0 : painted == -1, "frame visibility");
            for (int y=17; y<17+area.Height; y++)
            for (int x=17; x<17+area.Width; x++)
                Assert(pixels[y * width + x] == 0xff0000, "transparent selection interior");
            int index = visible ? painted : pixels.Length / 2;
            long xy = ((long)(bounds.Y + index / width) << 32) | (uint)(bounds.X + index % width);
            Assert(WindowFromPoint(xy) == handle, "pass through border");
            if (checkFocus) Assert(GetForegroundWindow() == handle, "preserve reader focus");
            Assert(engine.Requests == calls, "no translation while toggling");
        }
        await CheckPixels(true);
        owner.ToggleFrame.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await CheckPixels(false);
        owner.ToggleFrame.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await CheckPixels(true);
        Console.WriteLine("PASS physical bounds, click-through, show and hide" + (checkFocus ? ", focus preserved" : ""));
    }

    private static async Task CheckFrameAtEdge(MainWindow owner, Window reader, FakeEngine engine, Preferences settings)
    {
        var readerHandle = new WindowInteropHelper(reader).Handle;
        var screens = WindowPlacement.Displays();
        foreach (var display in screens)
        {
            var work = display.Work;
            var bounds = ScreenCapture.DisplayFor(new Region(work.X, work.Y, 1, 1));
            // Put only our own red test window under this edge selection.
            for (int i = 0; i < 2; i++)
                Assert(SetWindowPos(readerHandle, -1, bounds.X, bounds.Y, 350, 260, 0x10), "move marker");
            await Task.Delay(180);
            reader.Activate();
            await Task.Delay(90);
            var inner = new Region(bounds.X+65, bounds.Y+70, 174, 84);
            var edge = new Region(bounds.X+55, bounds.Y, 148, 98);
            int previous = 0;
            foreach (var style in new[] { "star", "focus", "bookmark", "badge" })
            {
                owner.SetRegion(inner);
                int beforeStyle = engine.Requests;
                Assert(owner.Commit(settings with { FrameStyle = style }, null, false) == null &&
                    engine.Requests == beforeStyle, "live frame restyle without translation");
                await CheckFrameToggle(owner, reader, inner, engine, GetForegroundWindow() == readerHandle);
                var preview = RegionFrame.BoundsFor(inner, bounds, display.Scale);
                int[] picture = Pixels(await ScreenCapture.GrabAsync(owner, preview, CancellationToken.None));
                int painted = picture.Count(p => p != 0xff0000);
                Assert(painted > 30 && painted != previous, "distinct frame style");
                previous = painted;
                owner.SetRegion(edge);
                await Task.Delay(125);
                var marker = Pixels(await ScreenCapture.GrabAsync(owner, edge, CancellationToken.None));
                Assert(marker.Any(p=>p != 0xff0000), "edge stroke is on-screen before capture");
                int calls = engine.Requests;
                owner.Go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for(int i = 0; i < 40 && engine.Requests == calls; i++) await Task.Delay(50);
                Assert(engine.Requests == calls + 1 && engine.LastImage != null, "edge translation executed once");
                var captured = Pixels(engine.LastImage!);
                Assert(captured.Length == edge.Width * edge.Height && Array.TrueForAll(captured, p => p == 0xff0000),
                    "no outline in captured image");
                await Task.Delay(120);
                var again = Pixels(await ScreenCapture.GrabAsync(owner, edge, CancellationToken.None));
                Assert(again.SequenceEqual(marker), "same frame restored after grab");
                Console.WriteLine($"PASS {style} at scale {display.Scale}, {painted} frame pixels, clean capture and restoration");
            }
        }
        var selected = owner.AreaText.Text;
        int before = engine.Requests;
        void CancelReselect()
        {
            _ = owner.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
                Application.Current.Windows.OfType<RegionPicker>().First().Close());
            owner.Reselect.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(owner.AreaText.Text == selected && owner.Chinese.Text == Sample.Zh &&
                engine.Requests == before, "cancel keeps exact previous result");
        }
        CancelReselect();
        Assert(owner.ToggleFrame.Content.Equals("隐藏边框"), "cancel restores visible border");
        owner.ToggleFrame.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        CancelReselect();
        Assert(owner.ToggleFrame.Content.Equals("显示边框"), "cancel respects hidden border");
        Assert(owner.Commit(settings with { FrameStyle = "star" },null,false) == null &&
            owner.ToggleFrame.Content.Equals("显示边框"), "restyle preserves hidden frame");
        await Task.Delay(370);
        owner.Go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for(int i = 0; i < 40 && engine.Requests == before; i++) await Task.Delay(50);
        Assert(engine.Requests == before + 1 && owner.ToggleFrame.Content.Equals("显示边框")
            && owner.AreaText.Text == selected, "hidden frame stays hidden after translation");
        owner.ToggleFrame.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        // Notify only our test window. No desktop settings are changed.
        Assert(PostMessage(new WindowInteropHelper(owner).Handle, 0x7e, 0, 0), "post WM_DISPLAYCHANGE");
        await Task.Delay(150);
        Assert(!owner.ToggleFrame.IsVisible && !owner.Reselect.IsVisible
            && owner.AlertText.Text.Contains("重新框选"), "display change invalidates frame and selection");
        Console.WriteLine("PASS cancel, hidden translation, display invalidation");
    }
}
