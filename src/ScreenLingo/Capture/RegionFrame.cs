using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ScreenLingo.Capture;

// A non-activating layered HWND. WS_EX_TRANSPARENT passes mouse input through
// even the painted part of the frame to windows belonging to other processes.
internal sealed class RegionFrame : IDisposable
{
    private const int Popup = unchecked((int)0x80000000);
    private const int NoActivate = 0x08000000, ToolWindow = 0x80, Transparent = 0x20;
    private const uint KeepFocus = 0x0010, ShowFrame = 0x0040;
    private readonly Region _area;
    private string _style;
    private bool _dark;
    private readonly HwndSource _source;
    private readonly Region _bounds;
    internal nint Handle => _source.Handle;

    // Draw outside the selected pixels wherever possible. At a monitor edge,
    // keep the corresponding stroke on this screen, never on its neighbour.
    internal static Region BoundsFor(Region area, Region display, double scale)
    {
        if (!display.Contains(area)) throw new ArgumentOutOfRangeException(nameof(area));
        int padding = (int)Math.Ceiling(32 * scale);
        int left = Math.Max(display.X, area.X - padding);
        int top = Math.Max(display.Y, area.Y - padding);
        int right = Math.Min(display.X + display.Width, area.X + area.Width + padding);
        int bottom = Math.Min(display.Y + display.Height, area.Y + area.Height + padding);
        return new Region(left, top, right - left, bottom - top);
    }

    internal RegionFrame(Region area, string style, bool dark)
    {
        _area = area;
        _style = style;
        _dark = dark;
        var display = ScreenCapture.DisplayFor(area);
        // Create inside the target monitor first so mixed-DPI displays use its scale.
        _source = new HwndSource(new HwndSourceParameters("译读 · 选区边框", area.Width, area.Height)
        {
            PositionX = area.X, PositionY = area.Y, WindowStyle = Popup,
            ExtendedWindowStyle = NoActivate | ToolWindow | Transparent,
            UsesPerPixelOpacity = true
        });
        try
        {
            _bounds = BoundsFor(area, display, _source.CompositionTarget.TransformToDevice.M11);
            _source.SizeToContent = SizeToContent.Manual;
            _source.RootVisual = new DrawingVisual();
            _source.DpiChanged += (_, _) => Draw();
            Draw();
        }
        catch
        {
            _source.Dispose();
            throw;
        }
    }

    internal void Restyle(string style, bool dark)
    {
        if (_style == style && _dark == dark) return;
        _style = style;
        _dark = dark;
        Draw();
    }

    private void Draw()
    {
        var visual = (DrawingVisual)_source.RootVisual;
        using var dc = visual.RenderOpen();
        var device = _source.CompositionTarget.TransformFromDevice;
        var area = Rect.Transform(new Rect(_area.X - _bounds.X, _area.Y - _bounds.Y,
            _area.Width, _area.Height), device);
        var size = Rect.Transform(new Rect(0, 0, _bounds.Width, _bounds.Height), device).Size;
        FrameArt.Draw(dc, area, size, _style, _dark, 1 / device.M11);
    }

    internal void Show()
    {
        if (!SetWindowPos(Handle, -1, _bounds.X, _bounds.Y, _bounds.Width, _bounds.Height, KeepFocus | ShowFrame))
            throw new InvalidOperationException("无法显示选区边框。");
    }

    internal void Hide() => ShowWindow(Handle, 0);
    public void Dispose() => _source.Dispose();

    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after,
        int x, int y, int width, int height, uint flags);
}
