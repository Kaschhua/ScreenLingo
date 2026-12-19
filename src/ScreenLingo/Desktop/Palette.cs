using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace ScreenLingo.Desktop;

internal static class Palette
{
    internal static SolidColorBrush CardBrush(Window window, int transparency, bool protectText)
    {
        var brush = ((SolidColorBrush)window.Resources["Surface"]).Clone();
        // Keep a minimum of 60% backing under protected text. Never fade the glyphs.
        // A zero-alpha layered pixel passes clicks to the window behind the sentence.
        brush.Opacity = Math.Max(1d / 255, 1 - transparency * (protectText ? .004 : .01));
        brush.Freeze();
        return brush;
    }

    private static bool SystemDark()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0;
        }
        catch (Exception) { return false; }
    }

    public static void Apply(Window window, string mode)
    {
        bool dark = mode == "dark" || mode == "system" && SystemDark();
        window.Resources["FrameNight"] = dark;
        void Set(string key, string day, string night)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? night : day));
            brush.Freeze();
            window.Resources[key] = brush;
        }
        Set("Canvas", "#EDF1FC", "#14182E");
        Set("Surface", "#FFFFFF", "#242A48");
        Set("Ink", "#22294E", "#F2F3FF");
        Set("Muted", "#525E82", "#B3BFE3");
        Set("Accent", "#5049BA", "#B9B4FF");
        Set("Primary", "#4B47BB", "#C1BAFA");
        Set("OnPrimary", "#FFFFFF", "#231D54");
        Set("Soft", "#E8EBFF", "#333961");
        Set("Field", "#DBE0F7", "#10142B");
        Set("Line", "#D5DBEE", "#384264");
        Set("Footer", "#E6EBFA", "#1C213E");
        Set("SelectedEdge", "#A9A5EB", "#837BC8");
        Set("Star", "#995808", "#FFCF73");
        Set("Haze", "#A198FF", "#665CBC");
        Set("Warning", "#FFF3E6", "#49311F");
        Set("WarningText", "#87401A", "#FFCD99");
        Set("InputBorder", "#A0ABCC", "#66759B");
        Set("Hover", "#13544DC4", "#20B9B4FF");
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
