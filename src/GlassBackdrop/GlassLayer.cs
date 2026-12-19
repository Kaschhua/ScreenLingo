using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace Yidu.Glass;

internal sealed class GlassLayer : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Pane(int X, int Y, int Width, int Height, int Radius, int ClipTop, int ClipBottom);

    private const string Library = "GlassBackdrop.dll";
    [DllImport(Library)] private static extern int CreateGlass(out nint layer);
    [DllImport(Library)] private static extern void HideGlass(nint layer);
    [DllImport(Library)] private static extern bool GlassVisible(nint layer);
    [DllImport(Library)] private static extern void DestroyGlass(nint layer);
    [DllImport(Library)] private static extern int PlaceGlassClipped(nint layer, nint hwnd, [In] Pane[] panes,
        int count, float sigma, float saturation);

    private nint _layer;
    private readonly Window _window;
    private static readonly DependencyPropertyDescriptor PinState =
        DependencyPropertyDescriptor.FromProperty(Window.TopmostProperty,typeof(Window));
    private readonly Action<GlassLayer> _arrange;
    private readonly nint _hwnd;
    private Pane[] _rects = new Pane[8];
    private int _count, _previous = -1;
    private bool _changed;
    private double _dpi;
    public string? Error { get; private set; }
    public float Blur { get; set; } = 8;
    public float Saturation { get; set; } = 1.35f;
    public bool Enabled { get; set; } = true;
    public bool Visible => _layer != 0 && GlassVisible(_layer);

    public GlassLayer(Window window, params Border[] cards)
        : this(window, layer => { foreach (var card in cards) layer.Add(card); }) { }

    public GlassLayer(Window window, Action<GlassLayer> arrange)
    {
        _window = window;
        _arrange = arrange;
        _hwnd = new WindowInteropHelper(window).Handle;
        try
        {
            int result = CreateGlass(out _layer);
            if (result < 0) Error = $"系统玻璃不可用 · {result:X8}";
            else _ = Visible; // Validate the clipping-aware native component before enabling it.
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            if (_layer != 0) DestroyGlass(_layer);
            _layer = 0;
            Error = "未加载玻璃组件，请完整解压程序";
        }
        window.LocationChanged += Changed;
        window.StateChanged += Changed;
        window.SizeChanged += Changed;
        window.Activated += Changed;
        PinState.AddValueChanged(window,Changed);
        window.IsVisibleChanged += VisibilityChanged;
        window.DpiChanged += DpiChanged;
        window.Closed += Closed;
    }

    private void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        // Hide synchronously before BitBlt. On Show, WPF propagates IsVisible to
        // child cards after the window event and may not run another layout pass.
        if (!_window.IsVisible) Update();
        else _window.Dispatcher.InvokeAsync(() => Update(), System.Windows.Threading.DispatcherPriority.Loaded);
    }
    private void DpiChanged(object sender, DpiChangedEventArgs e) => Update();
    private void Changed(object? sender, EventArgs e) => Update();
    private void Closed(object? sender, EventArgs e) => Dispose();

    private int Px(double value) => (int)Math.Round(value * _dpi);

    // Only visible cards contribute to the native mask. Keep the original radii at the
    // scroll boundaries and clip after rounding so expanding a long card stays accurate.
    public void Add(Border card, FrameworkElement? viewport = null, Border? extendTo = null)
    {
        if (!card.IsVisible || card.ActualWidth < 1 || card.ActualHeight < 1) return;
        var pos = card.TranslatePoint(default, _window);
        double bottom = extendTo == null ? pos.Y + card.ActualHeight
            : extendTo.TranslatePoint(new Point(0,extendTo.ActualHeight), _window).Y;
        double topClip = viewport?.TranslatePoint(default,_window).Y ?? 0;
        double bottomClip = viewport == null ? _window.ActualHeight : topClip + viewport.ActualHeight;
        if (bottom <= topClip || pos.Y >= bottomClip) return;
        var pane = new Pane(Px(pos.X),Px(pos.Y),Px(card.ActualWidth),Px(bottom)-Px(pos.Y),
            Px(card.CornerRadius.TopLeft),Px(topClip),Px(bottomClip));
        if (_count == _rects.Length) Array.Resize(ref _rects,_count*2);
        if (_rects[_count] != pane) _changed = true;
        _rects[_count++] = pane;
    }

    public void Update(bool force = true)
    {
        if (_layer == 0) return;
        _count = 0;
        _changed = false;
        if (Enabled && _window.IsVisible && _window.WindowState != WindowState.Minimized)
        {
            _dpi = VisualTreeHelper.GetDpi(_window).DpiScaleX;
            _arrange(this);
        }
        if (!force && !_changed && _count == _previous) return;
        _previous = _count;
        if (_count == 0) { HideGlass(_layer); return; }
        int hr = PlaceGlassClipped(_layer,_hwnd,_rects,_count,(float)(Blur*_dpi),Saturation);
        if (hr < 0)
        {
            Error = $"材质不可用 · {hr:X8}";
            HideGlass(_layer);
        }
        else Error = null;
    }

    public void Dispose()
    {
        _window.LocationChanged -= Changed;
        _window.StateChanged -= Changed;
        _window.SizeChanged -= Changed;
        _window.Activated -= Changed;
        PinState.RemoveValueChanged(_window,Changed);
        _window.IsVisibleChanged -= VisibilityChanged;
        _window.DpiChanged -= DpiChanged;
        _window.Closed -= Closed;
        if (_layer == 0) return;
        DestroyGlass(_layer);
        _layer = 0;
    }
}
