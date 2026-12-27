using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using ScreenLingo.Desktop;
using Yidu.Glass;

namespace ScreenLingo;

public partial class MainWindow
{
    private GlassLayer? _glass;
    private bool _previewMist;
    private string ActiveTheme => _previewMist ? "glass" : _prefs.Theme;
    private bool MistSelected => ActiveTheme == "glass";
    private bool IsCompact => Compact.IsChecked == true;
    private static readonly DependencyProperty LightPointProperty = DependencyProperty.Register(
        "LightPoint",typeof(Point),typeof(MainWindow),new PropertyMetadata(new Point(.14,0)));

    private Brush WithHighlight(Brush tint)
    {
        var rect = new RectangleGeometry(new Rect(0,0,1,1));
        var shine = new RadialGradientBrush
        {
            RadiusX=.58, RadiusY=.75,
            Opacity=Math.Min(1,(100-_prefs.GlassTransparency)/50.0) * (Resources["FrameNight"] is true ? .37 : .72),
            GradientStops={new GradientStop(Color.FromArgb(77,255,255,255),0),new GradientStop(Colors.Transparent,1)}
        };
        // Style resources can be frozen by WPF. Bind the moving light to the window.
        var position = new Binding { Source=this, Path=new PropertyPath(LightPointProperty), Mode=BindingMode.OneWay };
        BindingOperations.SetBinding(shine,RadialGradientBrush.CenterProperty,position);
        BindingOperations.SetBinding(shine,RadialGradientBrush.GradientOriginProperty,position);
        return new DrawingBrush(new DrawingGroup
        {
            Children={new GeometryDrawing(tint,null,rect), new GeometryDrawing(shine,null,rect)}
        });
    }
    internal bool GlassVisible => _glass?.Visible == true;

    private void ArrangeGlass(GlassLayer layer)
    {
        if (!IsCompact)
        {
            layer.Add(Shell);
            return;
        }
        layer.Add(TitleBar, extendTo:ToolCard);
        layer.Add(SingleCard,Scroll);
        layer.Add(HintCard,Scroll);
        if (SentenceRows.IsVisible)
            foreach (Border row in SentenceRows.Children) layer.Add(row,Scroll);
    }

    private void SyncGlass(object? sender, EventArgs e)
    {
        if (_glass is not { Enabled: true } layer) return;
        layer.Update(force:false);
        if (layer.Error != null) ApplyReadingWindow();
    }

    private bool PrepareGlass(bool glass)
    {
        bool requested = glass && _prefs.GlassSoftness > 0 && !SystemParameters.HighContrast;
        if (requested && _glass == null && new WindowInteropHelper(this).Handle != 0)
        {
            _glass = new GlassLayer(this,ArrangeGlass);
            LayoutUpdated += SyncGlass;
        }
        if (_glass == null) return false;
        _glass.Enabled = requested && _glass.Error == null;
        _glass.Saturation = 1.18f;
        _glass.Blur = MathF.Round(_prefs.GlassSoftness * _prefs.GlassSoftness * .0025f);
        _glass.Update();
        if (_glass.Error == null) return false;
        _glass.Enabled = false;
        return requested;
    }

    private void SwitchGlass(object sender, RoutedEventArgs e)
    {
        if (!MistSelected || _capturing) return;
        _prefs = _prefs with { DarkGlass = !_prefs.DarkGlass };
        RefreshStyle();
    }

    private void CompactChanged(object sender, RoutedEventArgs e)
    {
        ApplyReadingWindow();
        AnimateSwitch(Compact);
        Refresh();
    }

    private void ApplyReaderLayout(bool floating)
    {
        bool compact = IsCompact;
        var slot = compact ? CompactSlot : BrandSlot;
        if (slot.Child == null)
        {
            (compact ? BrandSlot : CompactSlot).Child = null;
            slot.Child = ReaderButtons;
        }
        Compact.ToolTip = compact ? "恢复完整界面" : "收起辅助信息，留出更多阅读空间";
        CompactSlot.Visibility = VisibleIf(compact);
        BrandRow.Visibility = BookLabel.Visibility = BookBadge.Visibility = VisibleIf(!compact);
        Landscape.Visibility = VisibleIf(!MistSelected && !compact);
        EmptyIcon.Visibility = VisibleIf(!compact && Scroll.ActualHeight >= 190);
        Hint.Visibility = VisibleIf(!compact);
        ModeRow.Margin = new Thickness(0,0,0,compact ? 6 : 12);
        Modes.Height = compact ? 34 : 40;
        Go.Height = compact ? 36 : 44;
        Go.Padding = compact ? new Thickness(7,5,7,5) : new Thickness(18,9,18,9);
        ToolCard.Padding = compact ? new Thickness(10,5,10,0) : new Thickness(18,16,18,0);
        ReadingArea.Margin = floating ? new Thickness(0,6,0,0) :
            compact ? new Thickness(10,0,10,6) : new Thickness(18,0,18,10);
    }

    // WPF requires a layered window before the HWND is created. All appearances
    // share it so switching the background never recreates the session or hotkeys.
    private void ApplyReadingWindow()
    {
        bool glass = MistSelected && ReaderPage.Visibility == Visibility.Visible;
        ToggleGlass.Visibility = VisibleIf(glass);
        ToggleGlass.Content = _prefs.DarkGlass ? "\uE706" : "\uE708";
        ToggleGlass.ToolTip = _prefs.DarkGlass ? "切换到浅色玻璃" : "切换到深色玻璃";
        bool floating = glass && IsCompact;
        bool fallback = PrepareGlass(glass);
        bool contrast = _prefs.GlassContrast || fallback || SystemParameters.HighContrast;
        var controls = Palette.MistBrush(this,_prefs.GlassTransparency,contrast,toolbar:true);
        bool dark = Resources["FrameNight"] is true;
        var card = Palette.MistBrush(this,_prefs.GlassTransparency,contrast);
        if (glass && !floating)
        {
            // The single glass sheet already supplies the base tint and highlight.
            card = card.Clone();
            card.Opacity = .45;
        }
        Resources["ReadingSurface"] = floating ? WithHighlight(card) : glass ? card : Resources["Surface"];
        var inset = ((SolidColorBrush)Resources["Soft"]).Clone();
        if (glass && !contrast)
            inset.Opacity = Math.Max(.04,(100-_prefs.GlassTransparency)/100.0 * (dark ? .5 : .6));
        inset.Freeze();
        Resources["ReadingInset"] = inset;
        ReaderPage.Resources["Line"] = glass ? Resources["MistEdge"] : Resources["Line"];
        ReaderPage.Resources["Muted"] = glass ? Resources["MistMuted"] : Resources["Muted"];

        Shell.Background = floating ? Brushes.Transparent : glass ? WithHighlight(controls) : (Brush)Resources["Canvas"];
        Shell.CornerRadius = glass && !floating ? new CornerRadius(16) : default;
        TitleBar.Background = floating ? WithHighlight(controls) : null;
        TitleBar.CornerRadius = floating ? new CornerRadius(16,16,0,0) : default;
        WindowLabel.Text = fallback ? "译读 ⚠" : _previewMist ? "预览" : "译读";
        // Keep a single visible logo without reducing space for the reading context.
        bool smallLogo = IsCompact || ReaderPage.Visibility != Visibility.Visible;
        CaptionLogo.Visibility = VisibleIf(smallLogo);
        WindowLabel.Visibility = VisibleIf(!smallLogo || fallback || _previewMist);
        WindowLabel.ToolTip = fallback ? "柔雾不可用，已增强底色。"+_glass?.Error : Title;
        RefreshReadingButton();
        ApplyReaderLayout(floating);
        ToolCard.Background = floating ? controls : null;
        ToolCard.CornerRadius = floating ? new CornerRadius(0,0,16,16) : default;
        HintCard.Background = floating ? controls : null;
        HintCard.Padding = floating ? new Thickness(12,5,12,5) : default;
        // Keep the fold control reachable even at the end of a long lesson.
        var slot = IsCompact ? FloatingStatus : ResultTools;
        if (slot.Child == null)
        {
            (IsCompact ? ResultTools : FloatingStatus).Child = null;
            slot.Child = ReadingActions;
        }
        ResultTools.Visibility = VisibleIf(!IsCompact);
        FooterCard.Background = glass ? null : (Brush)Resources["Footer"];
        FooterCard.BorderThickness = glass ? default : new Thickness(0,1,0,0);
        UpdateCompactHeight();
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
