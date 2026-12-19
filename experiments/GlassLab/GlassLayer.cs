using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace GlassLab;

internal sealed class GlassLayer : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Pane { public int X, Y, Width, Height, Radius; }

    private const string Library = "GlassBackdrop.dll";
    [DllImport(Library)] private static extern int CreateGlass(out nint layer);
    [DllImport(Library)] private static extern void HideGlass(nint layer);
    [DllImport(Library)] private static extern void DestroyGlass(nint layer);
    [DllImport(Library)] private static extern int PlaceGlass(nint layer, nint hwnd, [In] Pane[] panes,
        int count, float sigma, float saturation, float opacity);

    private nint _layer;
    private readonly Window _window;
    private readonly Border[] _cards;
    private readonly nint _hwnd;
    public string? Error { get; private set; }
    public float Blur { get; set; } = 8;
    public float Saturation { get; set; } = 1.35f;
    public float Mix { get; set; } = 1;
    public bool Enabled { get; set; } = true;

    public GlassLayer(Window window, params Border[] cards)
    {
        _window = window;
        _cards = cards;
        _hwnd = new WindowInteropHelper(window).Handle;
        try
        {
            int result = CreateGlass(out _layer);
            if (result < 0) Error = $"系统玻璃不可用 · {result:X8}";
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            Error = "未加载玻璃组件，请完整解压程序";
        }
        window.LocationChanged += Changed;
        window.StateChanged += Changed;
        window.SizeChanged += Changed;
        window.Activated += Changed;
        window.IsVisibleChanged += VisibilityChanged;
        window.Closed += (_, _) => Dispose();
    }

    private void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => Update();
    private void Changed(object? sender, EventArgs e) => Update();

    public void Update()
    {
        if (_layer == 0) return;
        if (!Enabled || !_window.IsVisible || _window.WindowState == WindowState.Minimized)
        {
            HideGlass(_layer);
            return;
        }
        var dpi = VisualTreeHelper.GetDpi(_window).DpiScaleX;
        int Px(double value) => (int)Math.Round(value * dpi);
        var rects = new Pane[_cards.Length];
        int count = 0;
        foreach (var card in _cards)
        {
            if (!card.IsVisible || card.ActualWidth < 1 || card.ActualHeight < 1) continue;
            var pos = card.TranslatePoint(default, _window);
            rects[count++] = new Pane { X=Px(pos.X), Y=Px(pos.Y), Width=Px(card.ActualWidth),
                Height=Px(card.ActualHeight), Radius=Px(card.CornerRadius.TopLeft) };
        }
        if (count == 0) { HideGlass(_layer); return; }
        int hr = PlaceGlass(_layer,_hwnd,rects,count,(float)(Blur*dpi),Saturation,Mix);
        if (hr < 0)
        {
            Error = $"材质不可用 · {hr:X8}";
            HideGlass(_layer);
        }
        else Error = null;
    }

    public void Dispose()
    {
        if (_layer == 0) return;
        DestroyGlass(_layer);
        _layer = 0;
    }
}
