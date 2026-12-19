using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace ScreenLingo.Capture;

// Shared by the desktop overlay and the four settings thumbnails. All measurements
// are device-independent here. The capture rectangle itself stays in physical pixels.
internal static class FrameArt
{
    private static readonly Geometry Spark = Geometry.Parse(
        "M 0,-1 L .21,-.27 1,0 .21,.27 0,1 -.21,.27 -1,0 -.21,-.27 Z");
    private static readonly Geometry Logo = Geometry.Parse(
        "M1,4 V1 H4 M10,1 H13 V4 M13,10 V13 H10 M4,13 H1 V10 M4,5 H10 M4,8 H8");
    private static readonly Geometry Ribbon = Geometry.Parse("M0,0 H14 V24 L7,19 0,24 Z");
    private static readonly Geometry Diamond = Geometry.Parse("M7,5 L10,8 7,11 4,8 Z");

    private static Color Tone(uint rgb, byte alpha = 255) =>
        Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    internal static void Draw(DrawingContext dc, Rect area, Size viewport, string style, bool dark, double pixelsPerDip)
    {
        var color = Tone(style switch
        {
            "focus" => dark ? 0x74eed0u : 0x007866u,
            "bookmark" => dark ? 0xff9c7au : 0xbd482cu,
            "badge" => dark ? 0x86ddffu : 0x10658cu,
            _ => dark ? 0xffda92u : 0x935b11u
        });
        var ink = new SolidColorBrush(color);
        var contrast = new SolidColorBrush(dark ? Tone(0x101a2b) : Tone(0xf9fffdu));
        var halo = new SolidColorBrush(contrast.Color) { Opacity = .60 };
        // When a selection touches a screen edge, keep the lines on that monitor.
        double left = Math.Max(1.5, area.Left - 3), top = Math.Max(1.5, area.Top - 3);
        double right = Math.Min(viewport.Width - 1.5, area.Right + 3);
        double bottom = Math.Min(viewport.Height - 1.5, area.Bottom + 3);
        if (right <= left || bottom <= top) return;
        var box = new Rect(new Point(left, top), new Point(right, bottom));
        double cx = left + box.Width / 2;

        // Keep even soft glows and rounded corners off the selected content.
        var clear = Rect.Intersect(area, new Rect(left + 1.5, top + 1.5,
            Math.Max(0, box.Width - 3), Math.Max(0, box.Height - 3)));
        if (!clear.IsEmpty && clear.Width > 0 && clear.Height > 0)
            dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude,
                new RectangleGeometry(new Rect(viewport)), new RectangleGeometry(clear)));
        else
            dc.PushClip(new RectangleGeometry(new Rect(viewport)));

        void Trace(Geometry line, double weight, double opacity = 1)
        {
            dc.PushOpacity(opacity);
            dc.DrawGeometry(null, new Pen(halo, weight + 1.6), line);
            dc.DrawGeometry(null, new Pen(ink, weight), line);
            dc.Pop();
        }
        void Line(double x, double y, double x2, double y2, double weight = 1, double opacity = 1) =>
            Trace(new LineGeometry(new Point(x, y), new Point(x2, y2)), weight, opacity);

        // Each trail starts at full strength and fades towards the middle.
        void Fade(double x, double y, double dx, double dy)
        {
            var from = new Point(x, y);
            var to = new Point(x + dx, y + dy);
            void Stroke(Color c, double width)
            {
                var brush = new LinearGradientBrush(c, Color.FromArgb(0, c.R, c.G, c.B), from, to)
                    { MappingMode = BrushMappingMode.Absolute };
                dc.DrawLine(new Pen(brush, width), from, to);
            }
            Stroke(Color.FromArgb(120, contrast.Color.R, contrast.Color.G, contrast.Color.B), 2.6);
            Stroke(color, 1.2);
        }

        void Star(double x, double y, double radius)
        {
            var glow = new RadialGradientBrush(Color.FromArgb((byte)(dark ? 95 : 54), color.R, color.G, color.B),
                Color.FromArgb(0, color.R, color.G, color.B));
            dc.DrawEllipse(glow, null, new Point(x,y), radius * 1.27, radius * 1.27);
            dc.PushTransform(new TranslateTransform(x,y));
            dc.PushTransform(new ScaleTransform(radius, radius));
            dc.DrawGeometry(ink, new Pen(halo, .9 / radius), Spark);
            dc.Pop();
            dc.Pop();
        }

        if (style == "badge")
        {
            Trace(new RectangleGeometry(box, 12, 12), 1.2, .85);
            bool above = top >= 23, below = viewport.Height - bottom >= 23;
            bool beside = !above && !below && (left >= 23 || viewport.Width - right >= 23);
            if (above || below || beside)
            {
                double badgeWidth = !beside && viewport.Width >= 74 ? 72 : 22;
                double x = beside ? (left >= 23 ? left - 22 : right) :
                    Math.Clamp(cx - badgeWidth / 2, 1, viewport.Width - badgeWidth - 1);
                double y = beside ? Math.Min(top, viewport.Height - 23) : above ? top - 22 : bottom;
                dc.PushTransform(new TranslateTransform(x,y));
                dc.DrawRoundedRectangle(ink, new Pen(halo, 1), new Rect(0,0,badgeWidth,22), 11, 11);
                bool full = badgeWidth >= 62;
                dc.PushTransform(new TranslateTransform(full ? (badgeWidth - 46) / 2 : (badgeWidth - 14) / 2,4));
                dc.DrawGeometry(null, new Pen(contrast, 1.45), Logo);
                dc.Pop();
                if (full)
                {
                    var label = new FormattedText("译读", CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                        new Typeface(new FontFamily("Microsoft YaHei UI"), FontStyles.Normal, FontWeights.SemiBold,
                            FontStretches.Normal), 12, contrast, pixelsPerDip);
                    dc.DrawText(label, new Point(badgeWidth / 2 - 2, (22 - label.Height) / 2));
                }
                dc.Pop();
            }
        }
        else if (style == "bookmark")
        {
            Line(left, top, left, bottom, 2.2);
            foreach (double y in new[] { top, bottom })
            {
                Fade(left,y,box.Width * .36,0);
                Fade(right,y,-box.Width * .11,0);
                Fade(right,y,0,(y == top ? 1 : -1) * Math.Min(20, box.Height / 3));
            }
            // Hang the tab outside the text, switching sides at the left screen edge.
            bool beside = left >= 16 || viewport.Width - right >= 16;
            double x = beside ? (left >= 16 ? left - 15 : right + 1) : left + 8;
            double yTab = beside ? Math.Min(top, viewport.Height - 25) : top >= 25 ? top - 24 : bottom;
            if (x + 14 <= viewport.Width && yTab + 24 <= viewport.Height)
            {
                dc.PushTransform(new TranslateTransform(x, yTab));
                dc.DrawGeometry(ink, new Pen(halo, 1), Ribbon);
                dc.DrawGeometry(contrast, null, Diamond);
                dc.Pop();
            }
        }
        else
        {
            double shortSide = Math.Min(box.Width, box.Height);
            bool focus = style == "focus";
            double arm = Math.Min(23, shortSide * .38);
            double curve = Math.Min(9, arm * .6);
            foreach (int sx in new[] { 1, -1 })
            foreach (int sy in new[] { 1, -1 })
            {
                double x = sx == 1 ? left : right, y = sy == 1 ? top : bottom;
                if (focus)
                {
                    dc.PushTransform(new TranslateTransform(x,y));
                    dc.PushTransform(new ScaleTransform(sx,sy));
                    var corner = new StreamGeometry();
                    using (var pen = corner.Open())
                    {
                        pen.BeginFigure(new Point(0,arm),false,false);
                        pen.LineTo(new Point(0,curve),true,true);
                        pen.QuadraticBezierTo(new Point(),new Point(curve,0),true,true);
                        pen.LineTo(new Point(arm,0),true,true);
                    }
                    Trace(corner, 2.4);
                    if (box.Width > 85) Line(arm+5,0,arm+8,0,2,.85);
                    dc.Pop();
                    dc.Pop();
                }
                else
                {
                    Fade(x,y,sx * box.Width * .42,0);
                    Fade(x,y,0,sy * box.Height * .43);
                    Star(x,y,Math.Min(10, shortSide * .37));
                }
            }
            if (box.Width > 90)
            foreach (double y in new[] { top, bottom })
            {
                if (focus) Line(cx-9,y,cx+9,y,2,.8);
                else
                {
                    double length = Math.Min(42,box.Width * .09);
                    Fade(cx,y,length,0);
                    Fade(cx,y,-length,0);
                    Star(cx,y,Math.Min(4.5, shortSide * .25));
                }
            }
        }
        dc.Pop();
    }
}
