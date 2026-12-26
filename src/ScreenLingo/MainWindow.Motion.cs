using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ScreenLingo.Study;
using ScreenLingo.Views;

namespace ScreenLingo;

public partial class MainWindow
{
    private readonly DispatcherTimer _receiptTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly TranslateTransform _sweep = new();
    private Action? _undoBookmark;
    private int _countRequest;

    private void SetupReadingMotion()
    {
        PositionPill(false);
        var press = new ScaleTransform();
        Go.RenderTransform = press;
        var pressed = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(
            Button.IsPressedProperty, typeof(Button));
        void OnPressChanged(object? sender, EventArgs e) => Motion.Press(press, Go.IsPressed);
        pressed.AddValueChanged(Go, OnPressChanged);
        Closed += (_, _) => pressed.RemoveValueChanged(Go, OnPressChanged);
        var brush = Shimmer.Background.Clone();
        brush.RelativeTransform = _sweep;
        Shimmer.Background = brush;
        _receiptTimer.Tick += (_, _) =>
        {
            if (!Receipt.IsMouseOver && !Receipt.IsKeyboardFocusWithin) DismissReceipt();
        };
        Loaded += (_, _) => RefreshBookCount();
        Closed += (_, _) => { DismissReceipt(); ShowActivity(false); };
    }

    private void PositionPill(bool animate)
    {
        int target = Study.IsChecked == true ? 1 : 0;
        int old = Grid.GetColumn(ModePill);
        Grid.SetColumn(ModePill,target);
        if (animate) Motion.Slide(ModePill, (old-target)*ModePill.ActualWidth);
    }

    private void AnimateSwitch(System.Windows.Controls.Primitives.ToggleButton toggle)
    {
        if (!toggle.IsLoaded || !Motion.Enabled) return;
        if (toggle.Template?.FindName("Thumb",toggle) is FrameworkElement thumb)
            Motion.Slide(thumb, toggle.IsChecked == true ? -15 : 15);
    }

    private void ShowActivity(bool busy)
    {
        bool animate = busy && Motion.Enabled;
        if (animate == (Shimmer.Visibility == Visibility.Visible)) return;
        Shimmer.Visibility = VisibleIf(animate);
        _sweep.BeginAnimation(TranslateTransform.XProperty, animate
            ? new DoubleAnimation(-1,1,TimeSpan.FromMilliseconds(1050)) { RepeatBehavior = RepeatBehavior.Forever }
            : null);
    }

    private async void RefreshBookCount()
    {
        int request = ++_countRequest;
        var book = LessonContent.Book;
        try
        {
            long count = await Task.Run(book.Count);
            if (request != _countRequest) return;
            BookCount.Text = count > 999 ? "999+" : count.ToString();
            BookCount.ToolTip = $"共 {count} 个单词和语法条目";
        }
        catch (Exception ex) when (LessonView.StorageError(ex))
        {
            if (request != _countRequest) return;
            BookCount.Text = "–";
            BookCount.ToolTip = "暂时无法读取学习本";
        }
    }

    private void DismissReceipt()
    {
        _receiptTimer.Stop();
        Receipt.Visibility = Visibility.Collapsed;
        _undoBookmark = null;
    }

    internal void BookmarkSaved(Bookmark item, Action? undo)
    {
        RefreshBookCount();
        if (undo == null || _lifetime.IsCancellationRequested || ReaderPage.Visibility != Visibility.Visible) return;
        DismissReceipt();
        _undoBookmark = undo;
        UndoSave.IsEnabled = true;
        UndoSave.Visibility = Visibility.Visible;
        ReceiptText.Text = $"已收藏  {item.Name}";
        Receipt.Visibility = Visibility.Visible;
        Motion.Reveal(Receipt,32,0);
        _receiptTimer.Start();
    }

    private async void UndoLastSave(object sender, RoutedEventArgs e)
    {
        var undo = _undoBookmark;
        if (undo == null) return;
        _receiptTimer.Stop();
        UndoSave.IsEnabled = false;
        try
        {
            await Task.Run(undo);
            LessonView.RefreshStars();
            RefreshBookCount();
            if (undo == _undoBookmark) DismissReceipt();
        }
        catch (Exception ex) when (LessonView.StorageError(ex))
        {
            if (undo != _undoBookmark) return;
            UndoSave.Visibility = Visibility.Collapsed;
            ReceiptText.Text = "撤销失败，请在学习本中查看";
            _receiptTimer.Start();
        }
    }
}
