using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using ScreenLingo.Capture;
using ScreenLingo.Engine;
using ScreenLingo.Desktop;
using ScreenLingo.Views;

namespace ScreenLingo;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly CancellationTokenSource _lifetime = new();
    private readonly ReadingSession _session;
    // Only fixed selections live past the current click.
    private Region? _area;
    private bool IsFixed => FixArea.IsChecked == true;
    private int _displayRevision;
    private RegionFrame? _frame;
    private bool _showFrame;
    private bool _frameFailed;
    private bool _capturing;
    private string? _captureError;
    private long _lastCapture;
    private Translation? _shown;
    private Lesson? _shownNotes;

    public MainWindow() : this(null, PreferenceStore.Default,
        Array.IndexOf(Environment.GetCommandLineArgs(),"--mist") >= 0) { }

    internal MainWindow(ReadingSession? session, PreferenceStore? store = null, bool previewMist = false)
    {
        _store = store;
        string? warning = null;
        _prefs = store?.Load(out warning) ?? new Preferences();
        _previewMist = previewMist && _prefs.Theme != "glass";
        _session = session ?? new ReadingSession(_prefs.Engine(), diagnose: LessonFailure.Record);
        InitializeComponent();
        StateChanged += (_, _) => { UpdateCaption(); UpdateCompactHeight(); };
        SetupCompactSizing();
        MouseMove += (_,e) =>
        {
            if (MistSelected && SystemParameters.ClientAreaAnimation && ActualWidth > 0)
                SetValue(LightPointProperty,new Point(e.GetPosition(this).X / ActualWidth,0));
        };
        ReaderPage.SizeChanged += (_, _) => Languages.Visibility = VisibleIf(ReaderPage.ActualWidth >= 428);
        SetupReadingMotion();
        Library.Exit += () =>
        {
            ReaderPage.Visibility = Visibility.Visible;
            ApplyReadingWindow();
            RefreshBookCount();
            Motion.Reveal(ReaderPage, MistSelected ? 0 : -8, 0);
            OpenBook.Focus();
        };
        Scroll.SizeChanged += (_, e) => EmptyIcon.Visibility = VisibleIf(!IsCompact && e.NewSize.Height >= 190);
        _timer.Tick += (_, _) => UpdateTime();
        _session.Changed += Refresh;
        _session.SetupNeeded += PromptForService;
        SetupWindow(warning);
        Closed += (_, _) =>
        {
            ClearFrame();
            _keys?.Dispose();
            _timer.Stop();
            _lifetime.Cancel();
            _session.Changed -= Refresh;
            _session.SetupNeeded -= PromptForService;
            _session.Clear();
        };
        Refresh();
    }

    private nint OnMessage(nint hwnd, int msg, nint wp, nint lp, ref bool handled)
    {
        const int DisplayChanged = 0x7e;
        const int SettingChanged = 0x1a;
        if (msg == SettingChanged || msg == DisplayChanged) QueueCompactFit();
        if (msg == SettingChanged && MistSelected)
            _ = Dispatcher.InvokeAsync(RefreshStyle);
        if (msg == DisplayChanged)
        {
            _displayRevision++;
            _ = Dispatcher.InvokeAsync(() => WindowPlacement.EnsureVisible(this), DispatcherPriority.ApplicationIdle);
            bool hadFixedArea = IsFixed && _area.HasValue;
            ClearFrame();
            _area = null;
            if (hadFixedArea)
            {
                _captureError = "显示设置已改变，请重新框选。";
                _session.Clear();
            }
        }
        return 0;
    }

    private void SelectionModeChanged(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        AnimateSwitch(FixArea);
        _captureError = null;
        if (IsFixed) RestoreFrame();
        else _frame?.Hide();
        Refresh();
    }

    private Region? SelectRegion(bool translateOnRelease)
    {
        var reader = GetForegroundWindow();
        int revision = _displayRevision;
        try
        {
            var region = ScreenCapture.Select(this, translateOnRelease);
            if (revision == _displayRevision) return region;
            _captureError = "显示设置已改变，请重新框选。";
        }
        catch (Exception) { _captureError = "无法显示选区，请检查显示器设置后重试。"; }
        finally
        {
            // Return focus only if the picker left it on our own window.
            var owner = new WindowInteropHelper(this).Handle;
            if (reader != 0 && reader != owner && GetForegroundWindow() == owner) _ = SetForegroundWindow(reader);
        }
        return null;
    }

    private void Pick(object sender, RoutedEventArgs e)
    {
        if (_capturing) return;
        if (!Library.Close()) return;
        if (IsFixed) PickFixed();
        else Run(sender, e);
    }

    private void PickFixed()
    {
        _capturing = true;
        _frame?.Hide();
        try
        {
            if (SelectRegion(translateOnRelease: false) is Region selected) SetRegion(selected);
        }
        finally { _capturing = false; RestoreFrame(); Refresh(); }
    }

    internal void SetRegion(Region selected)
    {
        ClearFrame();
        _area = selected;
        _showFrame = true;
        if (!_capturing) RestoreFrame();
        _captureError = null;
        _session.Clear();
    }

    private void ClearFrame()
    {
        _frame?.Dispose();
        _frame = null;
        _showFrame = _frameFailed = false;
    }

    private void RestoreFrame()
    {
        if (!IsFixed || !_showFrame || _area is not Region area || !IsLoaded || _lifetime.IsCancellationRequested) return;
        try
        {
            _frame ??= new RegionFrame(area, _prefs.FrameStyle, (bool)Resources["FrameNight"]);
            _frame.Show();
            _frameFailed = false;
        }
        catch (Exception)
        {
            // The hint is optional. Preserve the user's selection and translation.
            ClearFrame();
            _frameFailed = true;
        }
    }

    private void ToggleRegionFrame(object sender, RoutedEventArgs e)
    {
        if (_capturing || !IsFixed || _area == null) return;
        if (_showFrame) ClearFrame();
        else
        {
            _showFrame = true;
            RestoreFrame();
        }
        Refresh();
    }

    private async void Run(object sender, RoutedEventArgs e)
    {
        if (_capturing || _editing) return;
        if (!Library.Close()) return;
        if (IsFixed && !_area.HasValue) { PickFixed(); return; }
        long now = Environment.TickCount64;
        if (IsFixed && _lastCapture != 0 && now - _lastCapture < 350) return;
        if (!ServiceReady()) return;
        _capturing = true;
        byte[] bytes;
        try
        {
            using var exclusion = IsFixed ? null : ScreenCapture.ExcludeUntilCaptured(this);
            var area = IsFixed ? _area : SelectRegion(translateOnRelease: true);
            if (area is not Region selected || _lifetime.IsCancellationRequested) return;
            int revision = _displayRevision;
            _lastCapture = IsFixed ? now : 0;
            _captureError = null;
            if (_session.Stage != Work.Idle) _session.Cancel();
            Refresh();
            // The frame can sit just inside a monitor edge. Hide before the
            // compositor flush, then restore before starting any network work.
            _frame?.Hide();
            bytes = await ScreenCapture.GrabAsync(this, selected, _lifetime.Token);
            if (_lifetime.IsCancellationRequested) return;
            if (_displayRevision != revision)
            {
                _captureError = "显示设置已改变，请重新框选。";
                return;
            }
        }
        catch (OperationCanceledException) { return; }
        catch (InvalidOperationException ex) { _captureError = ex.Message; return; }
        catch (Exception) { _captureError = "截图失败，请重新框选或缩小范围。"; return; }
        finally { _capturing = false; RestoreFrame(); Refresh(); }

        await _session.TranslateAsync(bytes, DateTime.Now);
    }

    private async void ModeChanged(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        PositionPill(true);
        await _session.SwitchAsync(Study.IsChecked == true);
    }

    private async void TryAgain(object sender, RoutedEventArgs e)
    {
        if (!IsFixed && _session.CanRetryImage) Run(sender, e);
        else if (ServiceReady()) await _session.RetryAsync();
    }
    private void Cancel(object sender, RoutedEventArgs e) => _session.Cancel();

    private void ShowBook(object sender, RoutedEventArgs e)
    {
        DismissReceipt();
        ReaderPage.Visibility = Visibility.Hidden;
        ApplyReadingWindow();
        Library.Open(LessonContent.Book);
        Motion.Reveal(Library, 12, 0);
    }

    private void Shortcut(object sender, KeyEventArgs e)
    {
        if (e.IsRepeat || _capturing) return;
        if (e.Key == Key.Escape && Library.Visibility == Visibility.Visible)
        {
            Library.Back();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && _session.Stage != Work.Idle) _session.Cancel();
        else if (e.Key == Key.Escape && ToggleResult.IsVisible && !_foldedVersion.HasValue) ToggleTranslation(sender,e);
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.R) Pick(sender, e);
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Enter) Run(sender, e);
        else return;
        e.Handled = true;
    }

    private async void CopyText(object sender, RoutedEventArgs e)
    {
        if (_session.Result is not { } result) return;
        try { Clipboard.SetText(result.Zh); Copy.Content = "已复制"; }
        catch (ExternalException) { Copy.Content = "剪贴板忙，请重试"; }
        await Task.Delay(1500);
        Copy.Content = "复制译文";
    }

    private static Visibility VisibleIf(bool show) => show ? Visibility.Visible : Visibility.Collapsed;
    private bool ShowingPrevious => _session.Stage == Work.Translating || _session.Error != null || _captureError != null;

    private void Refresh()
    {
        var result = _session.Result;
        bool busy = _session.Stage != Work.Idle;
        bool previous = ShowingPrevious;
        Go.IsEnabled = Reselect.IsEnabled = ToggleFrame.IsEnabled = Retry.IsEnabled = Settings.IsEnabled = !_capturing;
        FixArea.IsEnabled = !_capturing;
        var fixedArea = IsFixed ? _area : null;
        AreaDetails.Visibility = VisibleIf(fixedArea.HasValue);
        SelectionHint.Visibility = VisibleIf(!IsCompact && result == null);
        FooterCard.Visibility = VisibleIf(!IsCompact);
        SelectionHint.Text = !IsFixed ? "每次翻译都重新框选" :
            fixedArea.HasValue ? "下次翻译会读取相同位置的新内容" : "先框选一次，之后翻译同一位置";
        ToggleFrame.Content = _showFrame ? "隐藏边框" : "显示边框";
        ToggleFrame.ToolTip = _showFrame ? "隐藏边框，保留翻译范围" : "在原屏幕上标出当前翻译范围";
        AreaText.Text = fixedArea is not { } a ? "" : _frameFailed ? "边框显示失败，可重试" :
            $"已固定  {a.Width} × {a.Height} px";
        AreaText.ToolTip = fixedArea is { } p ? $"左上角坐标  ({p.X}, {p.Y})" : null;
        GoLabel.Text = !IsFixed ? "框选并翻译" : !_area.HasValue ? "选择固定区域" :
            busy ? "重新截取并翻译" : "翻译固定区域";
        string key = !IsFixed || _area.HasValue ? ActiveRun : ActivePick;
        GoKey.Text = key;
        GoKey.Visibility = VisibleIf(!IsCompact && key.Length > 0 && !busy);
        Reselect.ToolTip = ActivePick.Length > 0 ? ActivePick : "Ctrl + R";
        Go.ToolTip = key.Length > 0 ? $"全局快捷键  {key}" : "Ctrl + Enter";
        if (IsCompact) Go.ToolTip += $"\n{ProviderLabel.Text}\n{Privacy.Text}";
        Stop.Visibility = VisibleIf(busy);
        Progress.Visibility = busy ? Visibility.Visible : Visibility.Hidden;
        int total = _session.Stage == Work.Explaining && _session.SentenceIndex == null
            ? result?.Sentences?.Length ?? 0 : 0;
        Progress.IsIndeterminate = busy && total == 0;
        Progress.Maximum = Math.Max(1,total);
        Progress.Value = total == 0 ? 0 : _session.CompletedSentences;
        ShowActivity(busy);
        _timer.IsEnabled = busy;
        UpdateTime();
        RetryBanner.Visibility = VisibleIf(_session.RetryStatus != null);
        RetryProgress.Text = _session.RetryStatus == null ? "" : $"{_session.RetryStatus}\n{_session.RetryReason}";
        RetryBanner.ToolTip = _session.RetryReason;
        var error = _captureError ?? _session.Error ?? (_session.Study && !previous ? _session.LessonError ?? _session.SentenceError : null);
        Alert.Visibility = VisibleIf(error != null);
        AlertText.Text = error;
        Retry.Visibility = VisibleIf(!busy && _captureError == null &&
            (_session.CanRetryImage || (_session.Study && _session.LessonError != null && result?.Source.Length <= ReadingSession.LessonLimit)));
        Retry.Content = _session.CanRetryImage ? (IsFixed ? "重试这张图" : "重新框选") :
            _session.Notes?.BySentence != null ? "重试缺失句" : "重试讲解";
        Empty.Visibility = VisibleIf(!IsCompact && result == null);
        ApplyResultVisibility();
        if (result == null)
        {
            Prompt.Text = busy ? "正在翻译选区" : fixedArea.HasValue ? "选区已就绪" : "框选想读的文字";
            Hint.Text = busy ? "可切换阅读模式，或按 Esc 取消。" :
                !IsFixed ? "在同一屏幕内拖出矩形，松开即可。\n想反复翻译同一位置，可打开「固定翻译区域」。" : !_area.HasValue ?
                "在屏幕上拖出矩形，松开后保留边框。\n点击「翻译固定区域」读取框内的文字。" :
                _session.Study ? "先显示译文，再补充语法和词汇。" : "点击「翻译固定区域」读取框内的文字。";
            if (_shown != null) LessonContent.Present(new Translation("", "", "other"), null);
            ClearParagraph();
            _shown = null;
            _shownNotes = null;
            Chinese.Text = "";
            return;
        }

        Label.Text = previous ? "上一次译文" : _session.Stage == Work.Explaining ? "正在生成讲解…" :
            _session.Study && _session.LessonError != null ? "译文已就绪" :
            _session.Study && _session.Notes is { } notes &&
            (notes.BySentence == null || Array.TrueForAll(notes.BySentence, note => note != null))
                ? "讲解已就绪" : "译文已就绪";
        Label.ToolTip = $"翻译时间  {_session.ResultTime:HH:mm:ss}";
        if (!ReferenceEquals(result, _shown))
        {
            ClearParagraph();
            if (result.Sentences != null && _shown is { Sentences: null })
                LessonContent.Present(new Translation("", "", "other"), null);
            Chinese.Text = result.Zh;
            Scroll.ScrollToTop();
            Motion.Reveal(ResultPanel, MistSelected ? 0 : 10, 0);
        }
        bool study = _session.Study && !previous;
        bool paragraph = result.Sentences is { Length: > 1 };
        Chinese.Visibility = VisibleIf(!paragraph);
        SingleCard.Visibility = Chinese.Visibility;
        NotesPane.Visibility = VisibleIf(study && !paragraph);
        ParagraphPane.Visibility = VisibleIf(paragraph);
        bool changed = !ReferenceEquals(result, _shown) || !ReferenceEquals(_shownNotes, _session.Notes);
        if (paragraph)
        {
            if (total > 0) Label.Text = $"生成讲解  {_session.CompletedSentences} / {total} 句";
            else Label.Text += $"   ·   {result.Sentences!.Length} 句";
            ShowParagraph(result, changed);
        }
        else if (changed)
        {
            LessonContent.Present(result, _session.Notes, _prefs);
            if (study && _session.Notes != null) Motion.Reveal(LessonContent.Inset, 0, 6);
        }
        _shown = result;
        _shownNotes = _session.Notes;
    }

    private void UpdateTime()
    {
        string translated = _session.Result == null ? "" : $"翻译 {_session.TranslationTime.TotalSeconds:F1} 秒";
        Timing.Text = _session.Stage switch
        {
            Work.Translating => $"翻译中  {_session.Elapsed.TotalSeconds:F1} 秒",
            Work.Explaining => $"讲解生成中  {_session.Elapsed.TotalSeconds:F1} 秒",
            _ when _session.Study && _session.Notes != null && _session.LessonTime > TimeSpan.Zero => $"{translated}   ·   讲解 {_session.LessonTime.TotalSeconds:F1} 秒",
            _ => translated
        };
    }
}
