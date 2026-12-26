using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using ScreenLingo.Study;

namespace ScreenLingo.Views;

public partial class BookView : UserControl
{
    internal event Action? Exit;
    private StudyBook _book = StudyBook.Local;
    private int _page, _revision;
    private Entry? _entry;
    private Button? _selected;
    private double _offset;
    private bool _dirty;
    private bool _hasPages;
    private bool Grammar => Points.IsChecked == true;

    public BookView()
    {
        InitializeComponent();
        SetupManagement();
        Transfer.Exit += CloseTransfer;
        Loaded += (_, _) => LessonView.Saved += OnSaved;
        Unloaded += (_, _) => LessonView.Saved -= OnSaved;
    }

    private void OnSaved(Bookmark item)
    {
        if (Visibility != Visibility.Visible) return;
        if (_entry != null) _dirty = true;
        else LoadPage();
    }

    internal void Open(StudyBook book)
    {
        _book = book;
        Visibility = Visibility.Visible;
        Return.Focus();
        _page = 0;
        LoadPage();
    }

    private void OpenTransfer(object sender, RoutedEventArgs e)
    {
        _debounce.Stop();
        BookContent.Visibility = Visibility.Collapsed;
        Transfer.Open(_book, Grammar, new BookFilter(Search.Text, _level - 1, SelectedLanguage, _order));
    }

    private void CloseTransfer()
    {
        Transfer.Hide();
        BookContent.Visibility = Visibility.Visible;
        ManageData.Focus();
        if (Transfer.Imported)
        {
            EndUndo();
            Reset(this, new RoutedEventArgs());
        }
        else LoadPage();
    }

    internal bool Close()
    {
        if (Visibility != Visibility.Visible) return true;
        if (!CanLeave()) return false;
        Transfer.Hide();
        BookContent.Visibility = Visibility.Visible;
        EndUndo();
        _debounce.Stop();
        ++_revision;
        Visibility = Visibility.Collapsed;
        Rows.Children.Clear();
        Details.Children.Clear();
        _entry = null;
        _selected = null;
        SetDetail(false);
        Exit?.Invoke();
        return true;
    }

    internal void Back()
    {
        if (!CanLeave()) return;
        if (Transfer.Visibility == Visibility.Visible) { Transfer.Back(); return; }
        if (_entry == null) { Close(); return; }
        ++_revision;
        _entry = null;
        SetDetail(false);
        Details.Children.Clear();
        Notice.Visibility = Visibility.Collapsed;
        if (_dirty) LoadPage();
        else
        {
            _selected?.Focus();
            ListScroll.ScrollToVerticalOffset(_offset);
        }
    }

    private void GoBack(object sender, RoutedEventArgs e) => Back();
    private void ToReader(object sender, RoutedEventArgs e) => Close();
    private void ChangeTab(object sender, RoutedEventArgs e) { _page = 0; LoadPage(); }
    private void Turn(object sender, RoutedEventArgs e) { _page += sender == Next ? 1 : -1; LoadPage(); }
    private void Reload(object sender, RoutedEventArgs e)
    {
        if (_entry == null) LoadPage();
        else LoadDetail(_entry);
    }

    private void SetDetail(bool detail)
    {
        ManageData.Visibility = detail ? Visibility.Collapsed : Visibility.Visible;
        Title.Text = detail ? (Grammar ? "语法详情" : "单词详情") : "学习本";
        Return.Content = detail ? "← 列表" : "← 翻译";
        CloseBook.Visibility = DetailScroll.Visibility = detail ? Visibility.Visible : Visibility.Collapsed;
        Tabs.Visibility = ListScroll.Visibility = detail ? Visibility.Collapsed : Visibility.Visible;
        Pages.Visibility = !detail && _hasPages ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Message(string title, string hint = "", bool retry = false)
    {
        Notice.Visibility = Visibility.Visible;
        Status.Text = title;
        Hint.Text = hint;
        Retry.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task<T?> Read<T>(Func<T> read) where T : class
    {
        int revision = ++_revision;
        Message("正在读取…");
        try
        {
            var result = await Task.Run(read);
            if (revision != _revision) return null;
            Notice.Visibility = Visibility.Collapsed;
            return result;
        }
        catch (Exception ex) when (LessonView.StorageError(ex) || ex is InvalidCastException)
        {
            if (revision == _revision)
                Message("无法读取学习本", ex is InvalidDataException ? ex.Message : "请检查本地数据库和文件访问权限。", true);
            return null;
        }
    }

    private async void LoadPage()
    {
        _debounce.Stop();
        Matches.Visibility = Visibility.Collapsed;
        _dirty = false;
        _selected = null;
        Rows.Children.Clear();
        ListScroll.ScrollToTop();
        Pages.Visibility = Visibility.Collapsed;
        bool grammar = Grammar;
        int page = _page;
        var book = _book;
        LangFilter.IsEnabled = false;
        var filter = new BookFilter(Search.Text, _level - 1, SelectedLanguage, _order);
        var data = await Read(() => book.Browse(grammar, page, filter));
        if (data == null) return;
        Words.Content = $"单词   {data.Words}";
        Points.Content = $"语法   {data.Grammar}";
        if (UpdateLanguages(data))
        {
            _page = 0;
            LoadPage();
            return;
        }
        long count = data.Matches;
        if (page > 0 && page * StudyBook.PageSize >= count)
        {
            _page = (int)(Math.Max(0, count - 1) / StudyBook.PageSize);
            LoadPage();
            return;
        }
        bool filtered = _level != 0 || SelectedLanguage != "" || !string.IsNullOrWhiteSpace(filter.Query);
        Matches.Visibility = filtered ? Visibility.Visible : Visibility.Collapsed;
        Matches.Text = $"符合条件的条目  {count}";
        long pages = (count + StudyBook.PageSize - 1) / StudyBook.PageSize;
        _hasPages = pages > 1;
        Pages.Visibility = pages > 1 ? Visibility.Visible : Visibility.Collapsed;
        Prev.IsEnabled = page > 0;
        Next.IsEnabled = page + 1 < pages;
        Position.Text = $"{page + 1} / {pages}";
        if (count == 0)
        {
            if (filtered) { Message("没有匹配的条目", "换个关键词，或点击「重置」清除筛选。"); return; }
            Message(grammar ? "还没有收藏语法" : "还没有收藏单词",
                "回到学习模式，点击讲解旁的 ☆ 就能收藏。");
            return;
        }
        foreach (var entry in data.Entries)
        {
            if (Rows.Children.Count > 0) Rows.Children.Add(Divider());
            var content = new StackPanel();
            var top = new DockPanel();
            var badge = Label($"{Levels[entry.Level + 1]} · {entry.Count} 例  ›", 12, entry.Level == 2 ? "Accent" : "Muted");
            badge.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(badge, Dock.Right);
            top.Children.Add(badge);
            var name = Label(entry.Name, 18, "Accent", true);
            name.Margin = new Thickness(0,0,10,0);
            if (entry.Reading.Length > 0)
                name.Inlines.Add(new Run("   " + entry.Reading) { FontSize = 13, FontWeight = FontWeights.Normal });
            top.Children.Add(name);
            content.Children.Add(top);
            var summary = Label(string.Join("  ·  ", new[] {entry.Pos, entry.Summary}.Where(s => s.Length > 0)), 14);
            summary.TextWrapping = TextWrapping.NoWrap;
            summary.TextTrimming = TextTrimming.CharacterEllipsis;
            summary.Margin = new Thickness(0,4,0,0);
            content.Children.Add(summary);
            var button = new Button { Content = content, Style = (Style)FindResource("EntryButton") };
            System.Windows.Automation.AutomationProperties.SetName(button, entry.Name + " " + summary.Text);
            button.Click += (_, _) =>
            {
                _debounce.Stop();
                _selected = button;
                _offset = ListScroll.VerticalOffset;
                LoadDetail(entry);
            };
            Rows.Children.Add(button);
        }
    }

    private async void LoadDetail(Entry entry)
    {
        _entry = entry;
        SetDetail(true);
        Return.Focus();
        Details.Children.Clear();
        DetailScroll.ScrollToTop();
        var book = _book;
        var items = await Read(() => book.Examples(entry));
        if (items == null) return;
        var header = new StackPanel();
        header.Children.Add(Label(entry.Name, 24, "Accent", true));
        string language = LanguageCode.Label(entry.Language);
        header.Children.Add(Label(string.Join("   ·   ", new[] {entry.Reading, entry.Pos, language}.Where(s => s.Length > 0)), 14));
        header.Children.Add(Label($"{entry.Created} 收藏    ·    {items.Count} 条语境", 12, "Muted"));
        var card = new Border { Child = header, Padding = new Thickness(15,10,15,14), CornerRadius = new CornerRadius(10) };
        card.SetResourceReference(BackgroundProperty, "Soft");
        Details.Children.Add(card);
        AddEditor(entry);
        foreach (var item in items)
        {
            var block = new StackPanel { Margin = new Thickness(4,12,4,16) };
            block.Children.Add(Label("收藏原句    " + item.Created, 12, "Muted"));
            var original = Label("", 17);
            int at = item.Original.IndexOf(item.Fragment, StringComparison.Ordinal);
            if (at < 0 || item.Fragment.Length == 0) original.Text = item.Original;
            else
            {
                original.Inlines.Add(new Run(item.Original[..at]));
                var highlight = new Run(item.Fragment) { FontWeight = FontWeights.SemiBold };
                highlight.SetResourceReference(ForegroundProperty, "Accent");
                original.Inlines.Add(highlight);
                original.Inlines.Add(new Run(item.Original[(at + item.Fragment.Length)..]));
            }
            block.Children.Add(original);
            block.Children.Add(Label(item.Translation, 15, "Muted"));
            var caption = Label(entry.Grammar ? item.Pattern : "本句释义", 14, "Accent", true);
            caption.Margin = new Thickness(0,14,0,2);
            block.Children.Add(caption);
            block.Children.Add(Label(item.Note, 15));
            if (item.Example.Length > 0)
            {
                var pair = new StackPanel();
                pair.Children.Add(Label("补充例句", 12, "Muted"));
                pair.Children.Add(Label(item.Example, 15));
                pair.Children.Add(Label(item.ExampleZh, 14, "Muted"));
                var extra = new Border { Child = pair, BorderThickness = new Thickness(2,0,0,0),
                    Margin = new Thickness(0,14,0,0), Padding = new Thickness(12,0,0,2) };
                extra.SetResourceReference(BorderBrushProperty, "Accent");
                block.Children.Add(extra);
            }
            Details.Children.Add(block);
            Details.Children.Add(Divider());
        }
    }

    private static Border Divider()
    {
        var line = new Border { Height = 1, Margin = new Thickness(8,0,8,0) };
        line.SetResourceReference(BackgroundProperty, "Line");
        return line;
    }

    private static TextBlock Label(string value, int size, string color = "Ink", bool bold = false)
    {
        var text = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, FontSize = size,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0,4,0,0) };
        text.SetResourceReference(ForegroundProperty, color);
        return text;
    }
}
