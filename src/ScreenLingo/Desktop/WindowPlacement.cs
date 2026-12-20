using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ScreenLingo.Desktop;

// Offsets and size use WPF units relative to this monitor's work area.
internal sealed record SavedPlacement(string Device, double Left, double Top,
    double Width, double Height, bool Maximized);

internal static class WindowPlacement
{
    internal readonly record struct Display(string Device, Int32Rect Work, double Scale, bool Primary,
        int InsetX = 0, int InsetY = 0);

    internal static double RemainingHeight(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == 0 || !GetWindowRect(hwnd, out var bounds) ||
            ReadDisplay(MonitorFromWindow(hwnd, 2)) is not Display display)
            return SystemParameters.WorkArea.Height;
        return Math.Max(0, display.Work.Y + display.Work.Height - bounds.Top) / display.Scale;
    }

    public static SavedPlacement? Capture(Window window)
    {
        try
        {
            nint hwnd = new WindowInteropHelper(window).Handle;
            const uint nearest = 2;
            if (hwnd == 0 || ReadDisplay(MonitorFromWindow(hwnd, nearest)) is not Display screen)
                return null;

            if (window.WindowState == WindowState.Normal)
            {
                if (!GetWindowRect(hwnd, out var bounds) || !bounds.IsValid) return null;
                return Save(screen, bounds.Rect, false);
            }

            // A minimized HWND can report (-32000,-32000). Read the normal bounds instead.
            var placement = new NativePlacement { Length = Marshal.SizeOf<NativePlacement>() };
            if (!GetWindowPlacement(hwnd, ref placement) || !placement.Normal.IsValid) return null;
            return SaveNormalBounds(screen, placement.Normal.Rect, window.WindowState, placement.Flags);
        }
        catch (Exception) { return null; } // A closing HWND or changing display can disappear.
    }

    internal static IReadOnlyList<Display> Displays()
    {
        var screens = new List<Display>();
        bool Collect(nint monitor, nint dc, nint rect, nint data)
        {
            try
            {
                if (ReadDisplay(monitor) is Display display) screens.Add(display);
            }
            catch (Exception) { return false; } // Never unwind through a native callback.
            return true;
        }
        return EnumDisplayMonitors(0, 0, Collect, 0) ? screens : [];
    }

    public static void Restore(Window window, SavedPlacement? saved)
    {
        try
        {
            nint hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == 0 || window.WindowState != WindowState.Normal) return;
            var screens = Displays();

            var minimum = new Size(window.MinWidth, window.MinHeight);
            var target = Resolve(saved, screens, minimum) ??
                Resolve(Capture(window), screens, minimum);
            if (target is not { } plan) return;

            var (bounds, screen, maximize) = plan;
            // On small, high-DPI desktops the usual WPF minimum may exceed the work area.
            window.MinWidth = Math.Min(minimum.Width, screen.Work.Width / screen.Scale);
            window.MinHeight = Math.Min(minimum.Height, screen.Work.Height / screen.Scale);

            const uint noActivateOrReorder = 0x0010 | 0x0004;
            // Moving across DPI boundaries can cause WPF to apply WM_DPICHANGED's
            // suggested rectangle during SetWindowPos. Correct it once if necessary.
            for (int i = 0; i < 2; i++)
            {
                if (GetWindowRect(hwnd, out var current) && current.Rect == bounds) break;
                if (!SetWindowPos(hwnd, 0, bounds.X, bounds.Y, bounds.Width, bounds.Height,
                        noActivateOrReorder)) return;
            }
            if (maximize) window.WindowState = WindowState.Maximized;
        }
        catch (Exception) { /* Keep the default WPF position if the desktop is unavailable. */ }
    }

    public static void EnsureVisible(Window window)
    {
        // Windows manages maximized/minimized windows on topology changes.
        // Never unminimize a background window or overwrite its normal bounds.
        Restore(window, null);
    }

    internal static SavedPlacement Save(Display screen, Int32Rect bounds, bool maximized) =>
        new(screen.Device, (bounds.X - screen.Work.X) / screen.Scale,
            (bounds.Y - screen.Work.Y) / screen.Scale, bounds.Width / screen.Scale,
            bounds.Height / screen.Scale, maximized);

    internal static SavedPlacement SaveNormalBounds(Display screen, Int32Rect workspace,
        WindowState state, uint flags)
    {
        // WINDOWPLACEMENT uses workspace coordinates, GetWindowRect uses desktop pixels.
        workspace.X += screen.InsetX;
        workspace.Y += screen.InsetY;
        const uint restoreToMaximized = 2;
        return Save(screen, workspace, state == WindowState.Maximized || (flags & restoreToMaximized) != 0);
    }

    internal static (Int32Rect Bounds, Display Screen, bool Maximize)? Resolve(
        SavedPlacement? saved, IReadOnlyList<Display> screens, Size minimum)
    {
        if (saved == null || string.IsNullOrWhiteSpace(saved.Device) ||
            !double.IsFinite(saved.Left) || !double.IsFinite(saved.Top) ||
            !double.IsFinite(saved.Width) || !double.IsFinite(saved.Height) ||
            saved.Width <= 0 || saved.Height <= 0 || screens.Count == 0) return null;

        var screen = screens[0];
        foreach (var candidate in screens)
        {
            if (candidate.Primary) screen = candidate;
            if (string.Equals(candidate.Device, saved.Device, StringComparison.OrdinalIgnoreCase))
            {
                screen = candidate;
                break;
            }
        }

        var work = screen.Work;
        double scale = screen.Scale;
        int Length(double value, double min, int available)
        {
            double lower = Math.Clamp(Math.Ceiling(min * scale), 1, available);
            return (int)Math.Clamp(Math.Round(value * scale), lower, available);
        }
        int width = Length(saved.Width, minimum.Width, work.Width);
        int height = Length(saved.Height, minimum.Height, work.Height);
        int x = work.X + (int)Math.Clamp(Math.Round(saved.Left * scale), 0, work.Width - width);
        int y = work.Y + (int)Math.Clamp(Math.Round(saved.Top * scale), 0, work.Height - height);
        return (new Int32Rect(x, y, width, height), screen, saved.Maximized);
    }

    private static Display? ReadDisplay(nint monitor)
    {
        if (monitor == 0) return null;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info) || info.Work.Right <= info.Work.Left ||
            info.Work.Bottom <= info.Work.Top || string.IsNullOrEmpty(info.Device)) return null;
        if (GetDpiForMonitor(monitor, 0, out uint dpi, out _) != 0 || dpi == 0) return null;
        return new Display(info.Device, info.Work.Rect, dpi / 96d, (info.Flags & 1) != 0)
        {
            InsetX = info.Work.Left - info.Bounds.Left,
            InsetY = info.Work.Top - info.Bounds.Top
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
        public readonly bool IsValid => Right > Left && Bottom > Top;
        public readonly Int32Rect Rect => new(Left, Top, Right - Left, Bottom - Top);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Bounds, Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePlacement
    {
        public int Length;
        public uint Flags, ShowCommand;
        public int MinX, MinY, MaxX, MaxY;
        public NativeRect Normal;
    }

    private delegate bool MonitorCallback(nint monitor, nint dc, nint rect, nint data);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorCallback callback, nint data);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(nint hwnd, ref NativePlacement placement);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
}
