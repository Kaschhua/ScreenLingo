using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ScreenLingo.Desktop;
using ScreenLingo.Views;

namespace ScreenLingo;

public partial class MainWindow
{
    private readonly DispatcherTimer _resizeTimer = new(DispatcherPriority.Render)
    {
        Interval = TimeSpan.FromMilliseconds(16)
    };
    private bool _fitQueued;
    private double _resizeStart, _resizeTarget;
    private long _resizeTime;
    private double _resizeDuration;
    private long? _foldedVersion;

    private void FoldTranslation(object sender, RoutedEventArgs e)
    {
        if (!IsCompact || _session.Result == null) return;
        _foldedVersion = _session.ResultVersion;
        ApplyResultVisibility();
        ExpandResult.Focus();
    }

    private void ExpandTranslation(object sender, RoutedEventArgs e)
    {
        if (_foldedVersion == null) return;
        _foldedVersion = null;
        ApplyResultVisibility();
        Motion.Reveal(ResultPanel, 0, 5);
        FoldResult.Focus();
    }

    private void ApplyResultVisibility()
    {
        bool hasResult = _session.Result != null;
        // Lesson updates (including retries) belong to the same translation.
        if (!IsCompact || !hasResult || _foldedVersion != _session.ResultVersion)
            _foldedVersion = null;
        bool folded = _foldedVersion.HasValue;
        ExpandResult.Visibility = VisibleIf(folded);
        FoldResult.Visibility = VisibleIf(IsCompact && hasResult && !folded);
        Scroll.Visibility = VisibleIf(!IsCompact || (hasResult && !folded));
        ResultPanel.Visibility = VisibleIf(hasResult && !folded);
        UpdateCompactHeight();
    }

    // Preserve the reading height separately while the user moves or resizes the toolbar.
    private bool _placementReady;
    private (double Height, double Minimum)? _readingSize;

    private SavedPlacement? ReadingPlacement()
    {
        var position = WindowPlacement.Capture(this);
        return position != null && _readingSize is { } size ? position with { Height = size.Height } : position;
    }

    private void UpdateCompactHeight()
    {
        if (!_placementReady) return;
        if (WindowState == WindowState.Minimized)
        {
            _resizeTimer.Stop();
            return;
        }
        if (IsCompact && ReaderPage.Visibility == Visibility.Visible && WindowState == WindowState.Normal)
        {
            if (ToolCard.ActualHeight <= 0) return;
            _readingSize ??= (WindowPlacement.Capture(this)?.Height ?? ActualHeight, MinHeight);
            QueueCompactFit();
        }
        else if (_readingSize is { } size)
        {
            _resizeTimer.Stop();
            var position = ReadingPlacement();
            _readingSize = null;
            Scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            MaxHeight = double.PositiveInfinity;
            MinHeight = size.Minimum;
            Height = size.Height;
            if (position != null) WindowPlacement.Restore(this, position);
        }
    }

    private void SetupCompactSizing()
    {
        ToolCard.SizeChanged += (_, _) => QueueCompactFit();
        ResultPanel.SizeChanged += (_, _) => QueueCompactFit();
        Receipt.SizeChanged += (_, _) => QueueCompactFit();
        Receipt.IsVisibleChanged += (_, _) => QueueCompactFit();
        LocationChanged += (_, _) => QueueCompactFit();
        DpiChanged += (_, _) => QueueCompactFit();
        Scroll.ScrollChanged += (_, e) =>
        {
            if (e.ExtentHeightChange != 0 || e.ViewportWidthChange != 0) QueueCompactFit();
        };
        _resizeTimer.Tick += (_, _) =>
        {
            double time = Math.Clamp((Environment.TickCount64 - _resizeTime) / _resizeDuration, 0, 1);
            if (time >= 1) _resizeTimer.Stop();
            SetCompactHeight(_resizeTarget + (_resizeStart - _resizeTarget) * Math.Pow(1 - time, 3));
        };
        Closed += (_, _) => { _placementReady = false; _resizeTimer.Stop(); };
    }

    // Let WPF finish measuring wrapped text and newly expanded lessons first.
    private void QueueCompactFit()
    {
        if (_fitQueued || _readingSize == null || !_placementReady) return;
        _fitQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            _fitQueued = false;
            if (_readingSize == null || !_placementReady || WindowState != WindowState.Normal) return;
            double chrome = TitleBar.ActualHeight + ToolCard.ActualHeight + Receipt.DesiredSize.Height;
            bool hasResult = Scroll.Visibility == Visibility.Visible;
            double content = hasResult ? ResultPanel.DesiredSize.Height + ReadingArea.Margin.Top +
                ReadingArea.Margin.Bottom : 0;
            double limit = Math.Max(chrome, WindowPlacement.RemainingHeight(this));
            double needed = Math.Ceiling(chrome + content);
            double target = Math.Min(limit, needed);
            // Avoid a transient scrollbar rewrapping the text during expansion.
            Scroll.VerticalScrollBarVisibility = needed > limit ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden;
            if (_resizeTimer.IsEnabled && Math.Abs(_resizeTarget - target) < .1) return;
            _resizeTimer.Stop();
            if ((!hasResult && !_foldedVersion.HasValue) || !Motion.Enabled || Math.Abs(ActualHeight - target) < 4 || ActualHeight > limit + 1)
            {
                SetCompactHeight(target);
                return;
            }
            _resizeStart = ActualHeight;
            _resizeDuration = target < _resizeStart ? 180 : 220;
            _resizeTarget = target;
            _resizeTime = Environment.TickCount64;
            _resizeTimer.Start();
        }, DispatcherPriority.Loaded);
    }

    private void SetCompactHeight(double height)
    {
        // Keep width user-controlled and let the system preserve the top edge.
        MinHeight = height;
        MaxHeight = height;
        Height = height;
    }
}
