using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ScreenLingo.Views;

internal static class Motion
{
    internal static bool Enabled => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;

    private static DoubleAnimation Ease(double from, double to, int ms) => new(from, to, TimeSpan.FromMilliseconds(ms))
    {
        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        FillBehavior = FillBehavior.Stop
    };

    private static DoubleAnimation Settle(double from, double to, int ms)
    {
        var animation = Ease(from, to, ms);
        animation.EasingFunction = new BackEase { Amplitude = .85, EasingMode = EasingMode.EaseOut };
        return animation;
    }

    internal static void Press(ScaleTransform scale, bool down)
    {
        double value = Enabled && down ? .975 : 1;
        var animation = !Enabled ? null : down ? Ease(scale.ScaleX, value, 85)
            : Settle(scale.ScaleX, value, 240);
        scale.ScaleX = scale.ScaleY = value;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    internal static void Slide(FrameworkElement target, double x)
    {
        if (!Enabled || !target.IsLoaded || x == 0) return;
        if (target.RenderTransform is TranslateTransform previous) x += previous.X;
        var translate = new TranslateTransform();
        target.RenderTransform = translate;
        translate.BeginAnimation(TranslateTransform.XProperty, Settle(x,0,260));
    }

    internal static void Reveal(FrameworkElement target, double x, double y)
    {
        if (!Enabled || !target.IsLoaded) return;
        var translate = new TranslateTransform();
        target.RenderTransform = translate;
        if (x != 0) translate.BeginAnimation(TranslateTransform.XProperty, Ease(x,0,210));
        if (y != 0) translate.BeginAnimation(TranslateTransform.YProperty, Ease(y,0,210));
        target.BeginAnimation(UIElement.OpacityProperty, Ease(.4,1,175));
    }

    internal static void Pop(FrameworkElement target)
    {
        if (!Enabled || !target.IsLoaded) return;
        target.RenderTransformOrigin = new Point(.5,.5);
        var scale = new ScaleTransform();
        target.RenderTransform = scale;
        var animation = new DoubleAnimation(.75,1,TimeSpan.FromMilliseconds(290))
        {
            EasingFunction = new BackEase { Amplitude = 3.4, EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }
}
