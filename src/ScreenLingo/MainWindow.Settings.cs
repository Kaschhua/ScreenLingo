using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using ScreenLingo.Desktop;
using ScreenLingo.Engine;
using ScreenLingo.Views;

namespace ScreenLingo;

public partial class MainWindow
{
    private Preferences _prefs;
    private readonly PreferenceStore? _store;
    private GlobalHotkeys? _keys;
    private bool _editing;
    private bool _needsConfirmation;
    private string ActivePick => _keys?.ActiveSelect ?? _prefs.SelectShortcut;
    private string ActiveRun => _keys?.ActiveTranslate ?? _prefs.TranslateShortcut;

    private void SetupWindow(string? warning)
    {
        _needsConfirmation = warning != null;
        _session.HasBasics = _prefs.HasBasics;
        Topmost = _prefs.Topmost;
        LessonContent.ShowReadings.IsChecked = _prefs.ShowReadings;
        Compact.IsChecked = _prefs.CompactMode;
        Compact.Checked += CompactChanged;
        Compact.Unchecked += CompactChanged;
        RefreshStyle();
        FixArea.IsChecked = _prefs.FixedSelection;
        if (_prefs.Study) Study.IsChecked = true;
        Message(warning);
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(handle)?.AddHook(OnMessage);
            Palette.Apply(this, ActiveTheme, _prefs.DarkGlass);
            ApplyReadingWindow();
            if (_store == null) return;
            _keys = new GlobalHotkeys(handle, PickFromKeyboard, TranslateFromKeyboard);
            if (!_keys.TryApply(_prefs.SelectShortcut, _prefs.TranslateShortcut, out var conflict))
                Message(conflict + "请在设置中更改。");
            Refresh();
        };
        Loaded += RestoreOnce;
        Closing += (_, e) =>
        {
            if (!Library.CanLeave()) { e.Cancel = true; return; }
            if (_store == null || _needsConfirmation) return;
            try { _store.Save(CurrentPreferences()); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, "偏好设置未能写入，下次可能无法恢复窗位。", "译读", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };
    }

    private void RestoreOnce(object sender, RoutedEventArgs e)
    {
        Loaded -= RestoreOnce;
        if (_store != null) WindowPlacement.Restore(this, _prefs.Placement);
        _placementReady = true;
        UpdateCompactHeight();
    }

    private Preferences CurrentPreferences() => _prefs with
    {
        CompactMode = IsCompact,
        FixedSelection = IsFixed, Topmost = Topmost, Study = _session.Study, ShowReadings = LessonContent.ShowReadings.IsChecked == true,
        Placement = ReadingPlacement() ?? _prefs.Placement
    };

    private void Message(string? text)
    {
        Notice.Text = text;
        Notice.Visibility = VisibleIf(!string.IsNullOrWhiteSpace(text));
    }

    private void RefreshStyle()
    {
        Palette.Apply(this, ActiveTheme, _prefs.DarkGlass);
        ApplyReadingWindow();
        _frame?.Restyle(_prefs.FrameStyle, (bool)Resources["FrameNight"]);
        Chinese.FontSize = _prefs.TextSize;
        Chinese.LineHeight = Math.Round(_prefs.TextSize * 1.62);
        LessonContent.SetSize(_prefs.TextSize);
        if (_shown?.Sentences != null)
        {
            if (SentenceRows.Children.Count > 0) ShowParagraph(_shown, true);
        }
        else if (_shown != null) LessonContent.Present(_shown, _shownNotes, _prefs);
        Languages.Text = (_prefs.Language switch { "ja" => "日语", "en" => "英语", _ => "自动" }) + "  →  简体中文";
        var api = _prefs.Active;
        ProviderLabel.Text = api != null ? $"{api.Label}  ·  {api.Model}" : _prefs.Agent.Label;
        ProviderLabel.ToolTip = api?.Endpoint.AbsoluteUri ?? ProviderLabel.Text;
        Privacy.Text = api != null
            ? $"图片发往 {api.Endpoint.IdnHost}，讲解每批最多 {ReadingSession.LessonBatchSize} 句。\n整轮最多重试 {ReadingSession.MaxLessonRetries} 次，按 API 账户计费。"
            : $"图片与讲解文本分开发送，讲解每批最多 {ReadingSession.LessonBatchSize} 句。\n整轮最多重试 {ReadingSession.MaxLessonRetries} 次，消耗账户额度。";
    }

    internal Func<Preferences, string?> CheckService { get; init; } = prefs => prefs.ServiceProblem(ApiCredential.Exists);

    private bool ServiceReady()
    {
        string? problem = _needsConfirmation
            ? "上次保存的配置无法读取，请确认翻译服务并保存。"
            : CheckService(_prefs);
        if (problem == null) return true;
        PromptForService(problem);
        return false;
    }

    private void PromptForService(string reason)
    {
        if (_editing || _capturing || _lifetime.IsCancellationRequested || !IsVisible) return;
        _editing = true;
        try
        {
            var prompt = new ServicePrompt(reason, ActiveTheme, _prefs.DarkGlass) { Owner = this };
            if (prompt.ShowDialog() == true) ShowServiceSettings();
        }
        finally { _editing = false; }
    }

    private void ShowServiceSettings()
    {
        var dialog = new SettingsWindow(CurrentPreferences() with { Theme = ActiveTheme }, Commit) { Owner = this };
        dialog.ShowDialog();
    }

    private void OpenSettings(object sender, RoutedEventArgs e)
    {
        if (_editing || _capturing) return;
        _editing = true;
        try { ShowServiceSettings(); }
        finally { _editing = false; }
    }

    internal string? Commit(Preferences next, string? newKey, bool forget)
    {
        string? target;
        try
        {
            next = next.Validate() with { CompactMode = IsCompact };
            target = next.Active?.CredentialTarget;
            if (newKey != null && (target == null || forget || !ApiCredential.IsValidKey(newKey)))
                return "请检查当前服务的 API 密钥。";
            if (forget)
            {
                if (target == null) return "请先选择要删除密钥的服务。";
                next = next.RemoveActive();
            }
            else if (target != null)
            {
                var key = newKey ?? ApiCredential.Read(target);
                if (key == null) return "当前地址没有保存的密钥，请输入 API 密钥。";
                next.Active!.CheckPublicFields(key);
            }
        }
        catch (TranslationException ex) { return ex.Message; }
        var original = CurrentPreferences();
        string activePick = ActivePick, activeRun = ActiveRun;
        string? warning = null;
        if (_keys != null && !_keys.TryApply(next.SelectShortcut, next.TranslateShortcut, out string msg))
        {
            if (next.SelectShortcut != original.SelectShortcut || next.TranslateShortcut != original.TranslateShortcut)
                return msg;
            warning = msg;
        }
        bool switchEngine = original.Active != next.Active || (next.Active == null && original.Agent != next.Agent)
            || original.Language != next.Language || newKey != null;
        try
        {
            _store?.Save(next);
            if (newKey != null) ApiCredential.Save(newKey, target!);
            else if (forget) ApiCredential.Delete(target!);
        }
        catch (Exception ex) when (ex is TranslationException or IOException or UnauthorizedAccessException)
        {
            _keys?.TryApply(activePick, activeRun, out _);
            try { _store?.Save(original); }
            catch (Exception) { return "无法写入偏好设置，请检查本机用户目录权限。"; }
            return ex is TranslationException ? ex.Message : "无法保存设置，请检查用户目录权限。";
        }

        _prefs = next;
        _previewMist = false;
        _session.HasBasics = next.HasBasics;
        _needsConfirmation = false;
        Message(warning);
        if (switchEngine)
        {
            _captureError = null;
            _session.ChangeEngine(_prefs.Engine());
        }
        RefreshStyle();
        Refresh();
        return null;
    }

    private void TranslateFromKeyboard()
    {
        if (_capturing || _editing || _lifetime.IsCancellationRequested) return;
        if (!Library.Close()) return;
        if (IsFixed && _area == null)
        {
            _captureError = ActivePick.Length > 0 ? $"请先按 {ActivePick} 选择区域。" : "请先点击「选择固定区域」。";
            Refresh();
            return;
        }
        Run(this, new RoutedEventArgs());
    }

    private void PickFromKeyboard()
    {
        if (_capturing || _editing || _lifetime.IsCancellationRequested) return;
        Pick(this, new RoutedEventArgs());
    }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint handle);
}
