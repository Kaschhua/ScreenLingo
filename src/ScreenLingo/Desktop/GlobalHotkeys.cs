using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace ScreenLingo.Desktop;

internal sealed class GlobalHotkeys : IDisposable
{
    public const string DefaultSelect = "Ctrl+Alt+R";
    public const string DefaultTranslate = "Ctrl+Alt+T";
    private const uint Alt = 1, Ctrl = 2, Shift = 4, NoRepeat = 0x4000;
    private const int WmHotkey = 0x0312;

    private sealed record Shortcut(string Name, uint Modifiers, uint Key)
    {
        // One id per combination, independent of which action currently uses it.
        public int Id => 0x5000 + (int)(Modifiers * 256 + Key);
    }

    private readonly Func<int, uint, uint, bool> _register;
    private readonly Action<int> _unregister;
    private readonly HwndSource? _source;
    private readonly Action? _selectAction;
    private readonly Action? _translateAction;
    private Shortcut? _select;
    private Shortcut? _translate;
    private bool _initialized;
    private bool _disposed;

    public string ActiveSelect => _select?.Name ?? "";
    public string ActiveTranslate => _translate?.Name ?? "";

    public GlobalHotkeys(nint hwnd, Action select, Action translate)
        : this((id, modifiers, key) => RegisterHotKey(hwnd, id, modifiers, key),
               id => UnregisterHotKey(hwnd, id))
    {
        _selectAction = select;
        _translateAction = translate;
        _source = HwndSource.FromHwnd(hwnd) ?? throw new ArgumentException("窗口句柄无效。", nameof(hwnd));
        _source.AddHook(OnMessage);
    }

    internal GlobalHotkeys(Func<int, uint, uint, bool> register, Action<int> unregister)
    {
        _register = register;
        _unregister = unregister;
    }

    public static bool TryNormalize(string input, out string normalized)
    {
        bool valid = TryParse(input, out var shortcut);
        normalized = shortcut?.Name ?? "";
        return valid;
    }

    private static bool TryParse(string input, out Shortcut? shortcut)
    {
        shortcut = null;
        if (input is null) return false;
        if (string.IsNullOrWhiteSpace(input)) return true;
        var parts = input.Split('+', StringSplitOptions.TrimEntries);
        if (parts.Length is < 3 or > 4) return false;
        uint modifiers = 0;
        foreach (var part in parts.AsSpan(0, parts.Length - 1))
        {
            uint flag = part.ToUpperInvariant() switch
            {
                "CTRL" => Ctrl, "ALT" => Alt, "SHIFT" => Shift, _ => 0u
            };
            if (flag == 0 || (modifiers & flag) != 0) return false;
            modifiers |= flag;
        }

        string key = parts[^1].ToUpperInvariant();
        uint vk;
        if (key.Length == 1 && char.IsAsciiLetterOrDigit(key[0])) vk = key[0];
        else if (key.Length is 2 or 3 && key[0] == 'F' && key[1] != '0' &&
                 uint.TryParse(key.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out uint number)
                 && number is >= 1 and <= 11 && key == $"F{number}")
            vk = 0x70u + number - 1;
        else return false;
        var name = ((modifiers & Ctrl) != 0 ? "Ctrl+" : "")
                 + ((modifiers & Alt) != 0 ? "Alt+" : "")
                 + ((modifiers & Shift) != 0 ? "Shift+" : "") + key;
        shortcut = new Shortcut(name, modifiers, vk);
        return true;
    }

    public bool TryApply(string select, string translate, out string message)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _source?.Dispatcher.VerifyAccess();
        var errors = new List<string>();
        if (!TryParse(select, out var nextSelect)) errors.Add("选区热键格式无效。");
        if (!TryParse(translate, out var nextTranslate)) errors.Add("翻译热键格式无效。");
        if (nextSelect != null && nextSelect == nextTranslate)
        {
            errors.Add("翻译热键与选区热键重复。");
            nextTranslate = null;
        }

        // Acquire only new combinations before releasing anything. Swapping costs no calls.
        if (_initialized && errors.Count > 0)
        {
            message = string.Concat(errors) + "已保留原有热键。";
            return false;
        }
        nextSelect = Reserve(nextSelect, "选区");
        nextTranslate = Reserve(nextTranslate, "翻译");
        if (_initialized && errors.Count > 0)
        {
            ReleaseUnlessKept(nextSelect, _select, _translate);
            ReleaseUnlessKept(nextTranslate, _select, _translate);
            errors.Add("已保留原有热键。");
        }
        else
        {
            ReleaseUnlessKept(_select, nextSelect, nextTranslate);
            ReleaseUnlessKept(_translate, nextSelect, nextTranslate);
            _select = nextSelect;
            _translate = nextTranslate;
        }
        _initialized = true;
        message = string.Concat(errors);
        return errors.Count == 0;

        Shortcut? Reserve(Shortcut? key, string label)
        {
            if (key == null || key == _select || key == _translate) return key;
            if (_register(key.Id, key.Modifiers | NoRepeat, key.Key)) return key;
            errors.Add($"{label}热键 {key.Name} 注册失败，可能已被占用。");
            return null;
        }
    }

    private void ReleaseUnlessKept(Shortcut? key, Shortcut? first, Shortcut? second)
    {
        if (key != null && key != first && key != second) _unregister(key.Id);
    }

    private nint OnMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (_disposed || message != WmHotkey || _source == null) return 0;
        bool isSelect = _select?.Id == wParam;
        var action = isSelect ? _selectAction :
                     _translate?.Id == wParam ? _translateAction : null;
        if (action == null) return 0;
        handled = true;
        _source.Dispatcher.InvokeAsync(() =>
        {
            if (!_disposed && (isSelect ? _select?.Id : _translate?.Id) == wParam)
                action();
        });
        return 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_source is { IsDisposed: false }) _source.RemoveHook(OnMessage);
        if (_select != null) _unregister(_select.Id);
        if (_translate != null) _unregister(_translate.Id);
        _select = _translate = null;
    }

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint hwnd, int id);
}
