using System;
using System.IO;
using System.Windows;
using ScreenLingo.Engine;
using ScreenLingo.Views;

namespace ScreenLingo;

public partial class MainWindow
{
    private void RefreshReadingButton()
    {
        var data = _prefs.Reading;
        bool configured = data.Text.Length > 0;
        ReadingButton.Visibility = ReaderPage.Visibility;
        ReadingTitle.Text = configured ? data.Summary : "阅读背景";
        ReadingIcon.Data = System.Windows.Media.Geometry.Parse(!configured ? "M0,5 H10 M5,0 V10" :
            data.Enabled ? "M1,1 H9 V12 L5,9 1,12 Z" : "M2,1 V11 M7,1 V11");
        ReadingChevron.Visibility = VisibleIf(configured);
        ReadingButton.SetResourceReference(ForegroundProperty, configured && !data.Enabled ? "Muted" : "Accent");
        ReadingButton.ToolTip = !configured ? "添加阅读背景" :
            $"阅读背景 · {(data.Enabled ? "已启用" : "已停用")}\n{data.Summary}";
    }

    private void EditReading(object sender, RoutedEventArgs e)
    {
        if (_editing || _capturing) return;
        _editing = true;
        try
        {
            var editor = new ReadingEditor(_prefs.Reading, ActiveTheme, _prefs.DarkGlass, SaveReading) { Owner=this };
            editor.ShowDialog();
        }
        finally { _editing = false; }
    }

    internal string? SaveReading(ReadingBackground draft)
    {
        if (_needsConfirmation) return "请先打开设置，确认翻译服务并保存。";
        var data = draft.Normalize();
        if (data == _prefs.Reading) return null;
        var next = CurrentPreferences() with { Reading=data };
        try { _store?.Save(next); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TranslationException)
        {
            return "保存失败，请检查本机用户目录权限后重试。";
        }
        if (data.Enabled || _prefs.Reading.Enabled)
        {
            var neutral = (next with { Reading=new() }).Engine();
            _session.ChangeBackground(data.Enabled ? next.Engine() : neutral, neutral);
        }
        _prefs = next;
        RefreshReadingButton();
        return null;
    }
}
