using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Path = System.Windows.Shapes.Path;

namespace ScreenLingo.Capture;

internal sealed class RegionPicker : Window
{
    private static readonly Brush Teal = new SolidColorBrush(Color.FromRgb(8, 117, 104));
    private readonly Region _display;
    private readonly RectangleGeometry _screen = new();
    private readonly RectangleGeometry _hole = new();
    private readonly Border _hint = new()
    {
        Background = Teal,
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(16, 9, 16, 9),
        Margin = new Thickness(0, 24, 0, 0),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Top,
        Child = new TextBlock
        {
            FontSize = 14,
            Foreground = Brushes.White
        }
    };

    private Point? _start;
    private Region? _result;
    private bool _closing;

    public static Region? Pick(IReadOnlyList<Region> displays, bool translateOnRelease)
    {
        // Show the other overlays after ShowDialog disables existing windows.
        // Each HWND has its own DPI and owns only its monitor's input.
        var dialog = new RegionPicker(displays[0], translateOnRelease);
        dialog.Loaded += (_, _) =>
        {
            for (int i = 1; i < displays.Count; ++i)
            {
                var overlay = new RegionPicker(displays[i], translateOnRelease) { Owner = dialog, ShowActivated = false };
                overlay.Closed += (_, _) =>
                {
                    if (!dialog._closing)
                        dialog.Close();
                };
                overlay.Show();
            }
        };
        dialog.ShowDialog();
        return dialog._result;
    }

    private RegionPicker(Region display, bool translateOnRelease)
    {
        ((TextBlock)_hint.Child).Text = translateOnRelease
            ? "拖动框选　·　松开即翻译　·　Esc 或右键取消"
            : "固定翻译区域　·　松开保留边框　·　Esc 或右键取消";
        _display = display;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        ShowInTaskbar = false;
        Topmost = true;
        Cursor = Cursors.Cross;
        Width = Height = 1;
        // Nonzero alpha keeps the layered window hit-testable inside the selection.
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        Content = new Grid
        {
            Background = Brushes.Transparent,
            Children =
            {
                new Path
                {
                    Data = new CombinedGeometry(GeometryCombineMode.Exclude, _screen, _hole),
                    Fill = new SolidColorBrush(Color.FromArgb(86, 5, 23, 25))
                },
                new Path { Data = _hole, Stroke = Brushes.White, StrokeThickness = 4 },
                new Path { Data = _hole, Stroke = Teal, StrokeThickness = 2 },
                _hint
            }
        };
        SizeChanged += (_, _) => _screen.Rect = new Rect(RenderSize);
        SourceInitialized += (_, _) => PositionOnDisplay();
        // Reapply physical bounds after the initial per-monitor DPI transition.
        Loaded += (_, _) => PositionOnDisplay();
        Closing += (_, _) => _closing = true;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Finish(null);
        };
        PreviewMouseRightButtonDown += (_, _) => Finish(null);
        LostMouseCapture += (_, _) =>
        {
            if (!_closing && _start.HasValue) Finish(null);
        };
    }

    private void PositionOnDisplay()
    {
        const uint NoActivate = 0x0010;
        if (!SetWindowPos(new WindowInteropHelper(this).Handle, -1, _display.X, _display.Y,
                _display.Width, _display.Height, NoActivate))
            throw new InvalidOperationException("无法显示框选窗口，请检查显示设置。");
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) => BeginDrag(e.GetPosition(this));
    protected override void OnMouseMove(MouseEventArgs e) => UpdateDrag(e.GetPosition(this));
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => CompleteDrag(e.GetPosition(this));

    internal void BeginDrag(Point local)
    {
        if (!CaptureMouse())
        {
            Finish(null);
            return;
        }
        _hint.Visibility = Visibility.Collapsed;
        _start = PointToScreen(local);
    }

    private Rect DragBounds(Point start, Point local)
    {
        var current = PointToScreen(local);
        current.X = Math.Clamp(Math.Round(current.X), _display.X, _display.X + _display.Width);
        current.Y = Math.Clamp(Math.Round(current.Y), _display.Y, _display.Y + _display.Height);
        return new Rect(new Point(Math.Round(start.X), Math.Round(start.Y)), current);
    }

    internal void UpdateDrag(Point local)
    {
        if (_start is not Point start) return;
        var bounds = DragBounds(start, local);
        _hole.Rect = new Rect(PointFromScreen(bounds.TopLeft), PointFromScreen(bounds.BottomRight));
    }

    internal void CompleteDrag(Point local)
    {
        if (_start is not Point start) return;
        var bounds = DragBounds(start, local);
        var selection = new Region((int)bounds.X, (int)bounds.Y, (int)bounds.Width, (int)bounds.Height);
        Finish(_display.Contains(selection) ? selection : null);
    }

    private void Finish(Region? result)
    {
        _start = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        var dialog = (RegionPicker?)Owner ?? this;
        dialog._result = result;
        if (!dialog._closing) dialog.Close();
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
