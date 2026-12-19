using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace ScreenLingo.Desktop;

internal static class Palette
{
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
        Set("Canvas", "#FFFFFF", "#182023");
        Set("Ink", "#182E2E", "#EBF4F2");
        Set("Muted", "#526C69", "#ADC3BF");
        Set("Accent", "#067264", "#79DECA");
        Set("Primary", "#087568", "#79DECA");
        Set("OnPrimary", "#FFFFFF", "#0B322D");
        Set("Soft", "#E5F5EF", "#203D39");
        Set("Field", "#EFF4F3", "#101719");
        Set("Line", "#DBE7E4", "#364946");
        Set("Footer", "#F4F8F7", "#131B1E");
        Set("Warning", "#FFF3E6", "#49311F");
        Set("WarningText", "#87401A", "#FFCD99");
        Set("InputBorder", "#B8CECA", "#58736F");
        Set("Hover", "#19087568", "#2378E4CF");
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
