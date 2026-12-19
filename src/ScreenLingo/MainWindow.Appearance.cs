using System.Windows;
using System.Windows.Media;
using ScreenLingo.Desktop;

namespace ScreenLingo;

public partial class MainWindow
{
    // WPF requires a layered window before the HWND is created. Both appearances
    // share it so switching the background never recreates the session or hotkeys.
    private void ApplyReadingWindow()
    {
        bool floating = _prefs.FloatingCards && ReaderPage.Visibility == Visibility.Visible;
        var controls = ((SolidColorBrush)Resources["Canvas"]).Clone();
        controls.Opacity = 1 - _prefs.CardTransparency * .002;
        controls.Freeze();
        var reading = floating
            ? Palette.CardBrush(this, _prefs.CardTransparency, _prefs.ProtectText)
            : (SolidColorBrush)Resources["Surface"];
        Resources["ReadingSurface"] = reading;

        Shell.Background = floating ? Brushes.Transparent : (Brush)Resources["Canvas"];
        TitleBar.Background = floating ? controls : (Brush)Resources["Canvas"];
        TitleBar.CornerRadius = floating ? new CornerRadius(16,16,0,0) : default;
        WindowLabel.Text = floating ? "⠿   轻透 · 悬浮卡" : Title;
        BrandRow.Margin = new Thickness(0,0,0,floating ? 10 : 19);
        Landscape.Visibility = VisibleIf(!floating);
        ToolCard.Background = floating ? controls : null;
        ToolCard.CornerRadius = floating ? new CornerRadius(0,0,16,16) : default;
        ToolCard.Padding = floating ? new Thickness(15,6,15,6) : new Thickness(18,16,18,0);
        ReadingArea.Margin = floating ? new Thickness(0,10,0,0) : new Thickness(18,0,18,10);
        WelcomeCard.Background = floating ? controls : null;
        HintCard.Background = floating ? controls : null;
        HintCard.Padding = floating ? new Thickness(12,5,12,5) : default;
        // Share the same copy/reading controls. In the floating style they stay
        // on the upper card so that only the sentences occupy the scroll region.
        var slot = floating ? FloatingStatus : ResultTools;
        if (slot.Child == null)
        {
            (floating ? ResultTools : FloatingStatus).Child = null;
            slot.Child = ReadingActions;
        }
        ResultTools.Visibility = VisibleIf(!floating);
        FooterCard.Background = floating ? controls : (Brush)Resources["Footer"];
        FooterCard.BorderThickness = floating ? default : new Thickness(0,1,0,0);
        FooterCard.CornerRadius = floating ? new CornerRadius(12) : default;
        FooterCard.Padding = floating ? new Thickness(14,6,14,6) : new Thickness(18,9,18,9);
    }

    private void UpdateCaption()
    {
        bool maximized = WindowState == WindowState.Maximized;
        MaximizeButton.Content = maximized ? "\uE923" : "\uE922";
        MaximizeButton.ToolTip = maximized ? "还原" : "最大化";
    }

    private void MinimizeWindow(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void CloseWindow(object sender, RoutedEventArgs e) => Close();
    private void MaximizeWindow(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }
}
