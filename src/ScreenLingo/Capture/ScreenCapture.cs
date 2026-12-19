using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ScreenLingo.Capture;

/// <summary>Physical pixels in virtual desktop coordinates. Right and bottom are exclusive.</summary>
public readonly record struct Region(int X, int Y, int Width, int Height)
{
    internal bool Contains(Region other) =>
        other.Width > 0 && other.Height > 0 && other.X >= X && other.Y >= Y &&
        (long)other.X + other.Width <= (long)X + Width &&
        (long)other.Y + other.Height <= (long)Y + Height;
}

public static class ScreenCapture
{
    // A free selection and its screenshot share one exclusion interval. The
    // inner Select/GrabAsync guards remain safe when called independently.
    internal static IDisposable ExcludeUntilCaptured(Window owner) => new HiddenWindow(owner);

    public static Region? Select(Window owner, bool translateOnRelease = false)
    {
        owner.VerifyAccess();
        var displays = Displays();
        using var hidden = new HiddenWindow(owner);
        return RegionPicker.Pick(displays, translateOnRelease);
    }

    public static async Task<byte[]> GrabAsync(Window owner, Region region, CancellationToken token)
    {
        owner.VerifyAccess();
        token.ThrowIfCancellationRequested();
        DisplayFor(region);
        int[] pixels;
        using (var hidden = new HiddenWindow(owner, region))
        {
            // Hide() updates the HWND before the desktop compositor presents its next frame.
            if (hidden.WasVisible) await Task.Delay(85, token);
            pixels = await Task.Run(() =>
            {
                // Wait for composition after hiding the panel, including its DWM shadow.
                if (DwmFlush() < 0)
                    throw new InvalidOperationException("桌面刷新失败，请稍后重试。");
                token.ThrowIfCancellationRequested();
                DisplayFor(region);
                return ReadPixels(region);
            }, token);
        }

        // Restore the panel before compressing the image.
        return await Task.Run(() => Encode(region, pixels, token), token);
    }

    internal static Region DisplayFor(Region region)
    {
        foreach (var display in Displays())
            if (display.Contains(region)) return display;
        throw new InvalidOperationException("选区已失效，请在同一屏幕内重新框选。");
    }

    private static List<Region> Displays()
    {
        var displays = new List<Region>();
        bool Collect(nint monitor, nint dc, ref NativeRect bounds, nint data)
        {
            displays.Add(new Region(bounds.Left, bounds.Top,
                bounds.Right - bounds.Left, bounds.Bottom - bounds.Top));
            return true;
        }

        if (!EnumDisplayMonitors(0, 0, Collect, 0) || displays.Count == 0)
            throw new InvalidOperationException("无法获取显示器范围，请检查显示设置。");
        return displays;
    }

    private sealed class HiddenWindow : IDisposable
    {
        private readonly Window? _window;
        private readonly bool _active;
        public bool WasVisible => _window != null;
        private const int DisableTransitions = 3;

        public HiddenWindow(Window window, Region? selection = null)
        {
            if (!window.IsVisible || window.WindowState == WindowState.Minimized)
                return;

            if (selection is Region area &&
                GetWindowRect(new WindowInteropHelper(window).Handle, out var bounds))
            {
                double shadow = 64 * VisualTreeHelper.GetDpi(window).DpiScaleX;
                if (bounds.Right + shadow <= area.X || bounds.Bottom + shadow <= area.Y ||
                    bounds.Left - shadow >= area.X + area.Width || bounds.Top - shadow >= area.Y + area.Height)
                    return;
            }

            _window = window;
            _active = window.IsActive;
            int disabled = 1;
            DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, DisableTransitions, ref disabled, 4);
            window.Hide();
            if (IsWindowVisible(new WindowInteropHelper(window).Handle) || window is MainWindow { GlassVisible:true })
            {
                Dispose();
                throw new InvalidOperationException("无法隐藏译读窗口，本次未截图。请移开窗口后重试。");
            }
        }

        public void Dispose()
        {
            if (_window == null || _window.Dispatcher.HasShutdownStarted ||
                new WindowInteropHelper(_window).Handle == 0)
                return;

            bool activate = _window.ShowActivated;
            try
            {
                _window.ShowActivated = _active;
                _window.Show();
            }
            finally
            {
                _window.ShowActivated = activate;
                int disabled = 0;
                DwmSetWindowAttribute(new WindowInteropHelper(_window).Handle, DisableTransitions, ref disabled, 4);
            }
        }
    }

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint handle);

    private static int[] ReadPixels(Region area)
    {
        const uint SourceCopyWithLayeredWindows = 0x40CC0020;
        var header = new BitmapInfoHeader
        {
            Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
            Width = area.Width,
            Height = -area.Height, // top-down rows
            Planes = 1,
            BitCount = 32
        };
        var screen = GetDC(0);
        nint memory = 0, bitmap = 0, previous = 0;
        try
        {
            if (screen == 0 || (memory = CreateCompatibleDC(screen)) == 0)
                throw CaptureError();
            bitmap = CreateDIBSection(screen, ref header, 0, out var buffer, 0, 0);
            if (bitmap == 0 || buffer == 0)
                throw CaptureError();
            previous = SelectObject(memory, bitmap);
            if (previous == 0 || !BitBlt(memory, 0, 0, area.Width, area.Height,
                    screen, area.X, area.Y, SourceCopyWithLayeredWindows) || !GdiFlush())
                throw CaptureError();

            var pixels = new int[checked(area.Width * area.Height)];
            Marshal.Copy(buffer, pixels, 0, pixels.Length);
            return pixels;
        }
        finally
        {
            if (previous != 0) SelectObject(memory, previous);
            if (bitmap != 0) DeleteObject(bitmap);
            if (memory != 0) DeleteDC(memory);
            if (screen != 0) ReleaseDC(0, screen);
        }
    }

    private static InvalidOperationException CaptureError() =>
        new("截图失败，请检查选区或切换到窗口模式后重试。");

    private static byte[] Encode(Region area, int[] pixels, CancellationToken token)
    {
        // The high byte of a 32-bit BI_RGB pixel is undefined.
        if (!Array.Exists(pixels, pixel => (pixel & 0xFFFFFF) != 0))
            throw new InvalidOperationException("选区全黑。请重新框选，或检查画面是否受保护或处于独占全屏。");

        token.ThrowIfCancellationRequested();
        var image = BitmapSource.Create(area.Width, area.Height, 96, 96, PixelFormats.Bgr32,
            null, pixels, checked(area.Width * 4));
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var output = new MemoryStream();
        encoder.Save(output);
        token.ThrowIfCancellationRequested();
        return output.ToArray();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, ImageSize;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ColorsUsed, ColorsImportant;
    }

    private delegate bool MonitorCallback(nint monitor, nint dc, ref NativeRect bounds, nint data);

    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorCallback callback, nint data);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out NativeRect bounds);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref BitmapInfoHeader info, uint usage, out nint data, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint target, int x, int y, int width, int height, nint source, int sx, int sy, uint operation);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
}
