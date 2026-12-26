using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace ScreenLingo.Desktop;

internal static class Palette
{
    internal static LinearGradientBrush MistBrush(Window window, int transparency, bool protectText, bool toolbar = false)
    {
        bool dark = window.Resources["FrameNight"] is true;
        var color = dark ? Color.FromRgb(20,24,46) : Color.FromRgb(240,238,255);
        double density = 1 - transparency * (protectText ? .004 : .01);
        double strength = Math.Min(1,density/.5);
        double alpha = density + (toolbar ? strength*(1-density)*.16 : 0);
        double edge = (1-alpha)*strength;
        // A minimum of one alpha step keeps the sentence clickable at 100%.
        Color Stop(double a) => Color.FromArgb((byte)Math.Clamp(Math.Round(a*255),1,255),color.R,color.G,color.B);
        var brush = new LinearGradientBrush
        {
            StartPoint=new Point(0,0), EndPoint=new Point(.88,1),
            GradientStops={ new GradientStop(Stop(alpha + edge*.12),0),
                new GradientStop(Stop(alpha),.48), new GradientStop(Stop(alpha+edge*.06),1) }
        };
        brush.Freeze();
        return brush;
    }

    internal static string LegacySystemTheme()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0 ? "dark" : "light";
        }
        catch (Exception) { return "light"; }
    }

    public static void Apply(Window window, string mode, bool darkGlass = false)
    {
        bool nightGlass = mode == "glass" && darkGlass;
        bool dark = mode == "dark" || nightGlass;
        window.Resources["FrameNight"] = dark;
        void Set(string key, string day, string night)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? night : day));
            brush.Freeze();
            window.Resources[key] = brush;
        }
        Set("Canvas", "#F4F5F8", "#101114");
        Set("Surface", "#FFFFFF", "#1D1F24");
        Set("Ink", "#16191F", nightGlass ? "#F5F7FF" : "#F6F7FB");
        Set("Muted", "#586170", nightGlass ? "#D8E4FF" : "#B8BFCC");
        Set("MistMuted", "#34405B", "#D8E4FF");
        Set("MistEdge", "#A4FFFFFF", "#61CFDFFF");
        Set("Accent", "#0062CC", nightGlass ? "#79C8FF" : "#72B6FF");
        Set("LessonAccent", "#0062CC", nightGlass ? "#65E0D0" : "#72B6FF");
        Set("Primary", "#0867DA", "#86C0FF");
        Set("OnPrimary", "#FFFFFF", "#061B33");
        Set("Soft", "#F1F6FC", "#242F3D");
        Set("Field", "#E4E7ED", "#0D0E11");
        Set("Line", "#E3E6EC", "#32353C");
        Set("Footer", "#F4F5F8", "#101114");
        Set("SelectedEdge", "#B4D4FA", "#416891");
        Set("SwitchOn", "#20A75A", "#30C96B");
        Set("SwitchOff", "#B9BFC9", "#585B64");
        Set("Star", "#995808", "#FFCF73");
        Set("Haze", "#82C1FF", "#2463AC");
        Set("Warning", "#FFF3E6", "#49311F");
        Set("WarningText", "#87401A", "#FFCD99");
        Set("InputBorder", "#A0ABCC", "#66759B");
        Set("Hover", "#120071EE", "#2063ADFF");
        nint handle = new WindowInteropHelper(window).Handle;
        if (handle != 0)
        {
            int value = dark ? 1 : 0;
            _ = DwmSetWindowAttribute(handle, 20, ref value, sizeof(int));
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int length);
}
