using System;
using System.Collections.Generic;
using ScreenLingo.Desktop;

namespace ScreenLingo.Checks;

internal static class HotkeyChecks
{
    public static void Run()
    {
        const string select = GlobalHotkeys.DefaultSelect;
        const string translate = GlobalHotkeys.DefaultTranslate;
        foreach (var (input, expected) in new[]
        {
            (" ", ""), (" alt + cTrL + r ", select), ("Shift+alt+9", "Alt+Shift+9"),
            ("Shift+Ctrl+f1", "Ctrl+Shift+F1"), ("Alt+Shift+CTRL+f11", "Ctrl+Alt+Shift+F11")
        })
            Check(GlobalHotkeys.TryNormalize(input, out var value) && value == expected, input);
        foreach (string input in new[]
        {
            "T", "Ctrl+T", "Ctrl+ctrl+T", "Ctrl+Shift+Shift+A", "Win+Alt+A", "Alt++Ctrl+T",
            "Ctrl+Alt+", "Ctrl+Alt+F12", "Ctrl+Alt+F0", "Ctrl+Alt+F01", "Ctrl+Alt+12",
            "Ctrl+Alt+中", "Ctrl+Alt+Shift", "Ctrl+Alt+T+T"
        })
            Check(!GlobalHotkeys.TryNormalize(input, out _), input);

        var registered = new Dictionary<int, (uint Mods, uint Key)>();
        uint blocked = 'T';
        int calls = 0;
        bool Register(int id, uint mods, uint key)
        {
            calls++;
            Check((mods & 0x4000) != 0, "MOD_NOREPEAT");
            if (key == blocked) return false;
            Check(!registered.ContainsValue((mods, key)), "注册重复组合");
            registered.Add(id, (mods, key));
            return true;
        }

        using var keys = new GlobalHotkeys(Register, id => Check(registered.Remove(id), "注销不存在的键"));
        Check(!keys.TryApply(select, translate, out var error) && error.Contains(translate), "启动冲突");
        Check(keys.ActiveSelect == select && keys.ActiveTranslate == "" && registered.Count == 1, "保留可用键");
        blocked = 'X';
        Check(keys.TryApply(select, translate, out error) && error == "" && calls == 3, "重试冲突键");
        Check(keys.TryApply(translate, select, out _) && calls == 3, "互换时不重注册");
        Check(!keys.TryApply("Ctrl+Alt+Y", "Ctrl+Alt+X", out _), "更新第二项冲突");
        Check(!keys.TryApply("Ctrl+Alt+X", "Ctrl+Alt+Y", out _), "更新第一项冲突");
        Check(!keys.TryApply(select, "alt+ctrl+r", out _), "重复组合");
        Check(!keys.TryApply("", "T", out _), "错误格式");
        Check(keys.ActiveSelect == translate && keys.ActiveTranslate == select &&
              registered.Count == 2 && registered.ContainsValue((0x4003u, 'T')) &&
              registered.ContainsValue((0x4003u, 'R')), "更新失败后回滚");
        Check(keys.TryApply("", "Ctrl+Shift+F11", out _) && keys.ActiveSelect == "" &&
              registered.Count == 1 && registered.ContainsValue((0x4006u, 0x7Au)), "单项禁用与 F11");
        Check(keys.TryApply("", "", out _) && registered.Count == 0, "全部禁用");
        Check(keys.TryApply("Alt+Shift+0", select, out _) && registered.ContainsValue((0x4005u, '0')), "重新注册");
        keys.Dispose();
        Check(registered.Count == 0 && keys.ActiveSelect == "" && keys.ActiveTranslate == "", "释放热键");
    }

    private static void Check(bool success, string scenario)
    {
        if (!success) throw new InvalidOperationException("热键检查失败：" + scenario);
    }
}
