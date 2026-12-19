using System;
using System.Text.Json;
using System.Windows;
using ScreenLingo.Desktop;
using static ScreenLingo.Desktop.WindowPlacement;

namespace ScreenLingo.Checks;

internal static class PlacementChecks
{
    public static void Run()
    {
        static void Check(bool passed, string message)
        {
            if (!passed) throw new InvalidOperationException("Placement: " + message);
        }

        var minimum = new Size(354, 405);
        var main = new Display("main", new Int32Rect(0, 40, 1920, 1040), 1, true, InsetY: 40);
        var left = new Display("left", new Int32Rect(-2560, -400, 2560, 1400), 1.5, false);
        var original = new Int32Rect(-2410, -340, 825, 1050);
        var saved = Save(left, original, true);
        Check(saved == new SavedPlacement("left", 100, 40, 550, 700, true), "DIP offsets");
        var copy = JsonSerializer.Deserialize<SavedPlacement>(JsonSerializer.Serialize(saved));
        Check(copy == saved && Resolve(copy, [main, left], minimum) == (original, left, true),
            "negative origin / maximized normal rectangle");
        var workspace = new Int32Rect(130, 220, 534, 680);
        var normal = Save(main, new Int32Rect(130, 260, 534, 680), false);
        Check(SaveNormalBounds(main, workspace, WindowState.Minimized, 0) == normal &&
            SaveNormalBounds(main, workspace, WindowState.Maximized, 0) == (normal with { Maximized = true }) &&
            SaveNormalBounds(main, workspace, WindowState.Minimized, 2) == (normal with { Maximized = true }),
            "normal bounds with top taskbar, maximize and minimize");

        foreach (double scale in new[] { 1, 1.25, 1.5, 2 })
        {
            var moved = left with { Scale = scale, Work = new Int32Rect(1920, 0, 2800, 1800) };
            var resolved = Resolve(saved, [main, moved], minimum);
            var expected = new Int32Rect(1920 + (int)(100 * scale), (int)(40 * scale),
                (int)Math.Round(550 * scale), (int)(700 * scale));
            Check(resolved == (expected, moved, true), "DPI change " + scale);
            var odd = new Int32Rect(2023, 71, 1023, 1051);
            Check(Resolve(Save(moved, odd, false), [moved], minimum)?.Bounds == odd,
                "physical pixel round trip " + scale);
        }

        var other = left with { Device = "other" };
        Check(Resolve(saved, [other, main], minimum) ==
            (new Int32Rect(100, 80, 550, 700), main, true), "disconnected monitor / top taskbar");
        var offscreen = saved with { Left = double.MaxValue, Top = -9000, Width = 1, Height = 1 };
        Check(Resolve(offscreen, [main], minimum)?.Bounds == new Int32Rect(1566, 40, 354, 405),
            "minimum dimensions and offscreen clamp");
        var small = new Display("small", new Int32Rect(-600, -770, 600, 770), 2, true);
        Check(Resolve(saved, [small], minimum)?.Bounds == small.Work, "minimum exceeds work area");
        Check(Resolve(saved with { Width = double.MaxValue, Height = double.MaxValue }, [left], minimum)?.Bounds
            == left.Work, "oversized dimensions");
        Check(Resolve(JsonSerializer.Deserialize<SavedPlacement>("{}"), [main], minimum) == null &&
            Resolve(saved with { Top = double.NaN }, [main], minimum) == null &&
            Resolve(saved with { Height = -5 }, [main], minimum) == null &&
            Resolve(saved, [], minimum) == null, "invalid saved placement or missing desktop");
        Console.WriteLine("PASS placement, DPI scaling, work areas and monitor fallback");
    }
}
