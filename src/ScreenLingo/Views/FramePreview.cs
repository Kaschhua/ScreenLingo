using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ScreenLingo.Capture;

namespace ScreenLingo.Views;

// This is a local drawing, not a screenshot. It uses the actual frame renderer.
public sealed class FramePreview : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(string), typeof(FramePreview),
        new FrameworkPropertyMetadata("star", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty NightProperty = DependencyProperty.Register(
        nameof(Night), typeof(bool), typeof(FramePreview),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty,value); }
    public bool Night { get => (bool)GetValue(NightProperty); set => SetValue(NightProperty,value); }

    protected override void OnRender(DrawingContext dc)
    {
        var size = RenderSize;
        if (size.Width < 90 || size.Height < 60) return;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var area = new Rect(26, 30, size.Width - 52, size.Height - 47);
        var bounds = new Rect(size);
        var sky = Night ? Color.FromRgb(36, 52, 79) : Color.FromRgb(219, 235, 238);
        var lake = Night ? Color.FromRgb(16, 26, 43) : Color.FromRgb(239, 245, 238);
        dc.DrawRoundedRectangle(new LinearGradientBrush(sky,lake,90), null, bounds, 6, 6);
        var sample = new FormattedText(area.Width < 118 ? "夏の空。" : "電車の音がした。",
            CultureInfo.GetCultureInfo("ja-JP"), FlowDirection.LeftToRight,
            new Typeface("Yu Mincho, Yu Gothic UI, Microsoft YaHei UI"), 14,
            new SolidColorBrush(Night ? Color.FromRgb(244,241,232) : Color.FromRgb(28,53,61)), dpi);
        dc.DrawText(sample, new Point((size.Width-sample.Width)/2, area.Y+(area.Height-sample.Height)/2));
        FrameArt.Draw(dc, area, size, Kind, Night, dpi);
    }
}
