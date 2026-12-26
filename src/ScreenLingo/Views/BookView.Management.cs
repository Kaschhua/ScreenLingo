using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using ScreenLingo.Study;

namespace ScreenLingo.Views;

public partial class BookView
{
    private static readonly string[] Levels = ["掌握程度", "陌生", "熟悉", "已掌握"];
    private string _wordLanguage = "", _grammarLanguage = "";
    private string SelectedLanguage
    {
        get => Grammar ? _grammarLanguage : _wordLanguage;
        set { if (Grammar) _grammarLanguage = value; else _wordLanguage = value; }
    }
    private LanguageCount[] _languages = [];
    private static readonly string[] Orders = ["最近收藏", "最早收藏", "例句最多"];
    private int _level, _order;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private readonly DispatcherTimer _expiry = new() { Interval = TimeSpan.FromSeconds(10) };
    private Action? _restore;
    private bool _writing;
    private bool _unsaved, _prompting;

    internal bool CanLeave()
    {
        if (_writing || _prompting || Transfer.Busy) return false;
        if (!_unsaved) return true;
        _prompting = true;
        try
        {
            if (MessageBox.Show(Window.GetWindow(this), "掌握程度或笔记尚未保存。放弃修改并离开吗？",
                "学习本", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return false;
            _unsaved = false;
            return true;
        }
        finally { _prompting = false; }
    }

    private void SetupManagement()
    {
        _debounce.Tick += (_, _) => { _debounce.Stop(); _page = 0; LoadPage(); };
        _expiry.Tick += (_, _) => EndUndo();
        Unloaded += (_, _) => { _debounce.Stop(); EndUndo(); };
    }

    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        Placeholder.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _debounce.Stop();
        _debounce.Start();
    }

    private bool UpdateLanguages(BookPage page)
    {
        long total = Grammar ? page.Grammar : page.Words;
        _languages = total == 0 ? [] : [new("", total), ..page.Languages];
        LangFilter.Visibility = total > 0 ? Visibility.Visible : Visibility.Collapsed;
        bool removed = SelectedLanguage != "" && !page.Languages.Any(l => l.Code == SelectedLanguage);
        if (removed) SelectedLanguage = "";
        LangLabel.Text = LanguageCode.Label(SelectedLanguage);
        LangFilter.ToolTip = LangLabel.Text;
        LangFilter.IsEnabled = true;
        return removed;
    }

    private void LanguageMenu(object sender, RoutedEventArgs e) => BuildLanguageMenu().IsOpen = true;

    internal ContextMenu BuildLanguageMenu()
    {
        var popup = new ContextMenu { PlacementTarget = LangFilter, Placement = PlacementMode.Bottom, MinWidth = 168 };
        foreach (var language in _languages)
        {
            var item = new MenuItem { Header = LanguageCode.Label(language.Code), IsChecked = language.Code == SelectedLanguage,
                InputGestureText = language.Count.ToString(), Tag = language.Code };
            item.Click += (_, _) =>
            {
                SelectedLanguage = language.Code;
                _page = 0;
                LoadPage();
            };
            popup.Items.Add(item);
        }
        return popup;
    }

    private void Menu(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        string[] options = button == LevelFilter ? Levels : Orders;
        int active = button == LevelFilter ? _level : _order;
        var popup = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        for (int i = 0; i < options.Length; i++)
        {
            int index = i;
            var item = new MenuItem { Header = options[i], IsChecked = i == active };
            item.Click += (_, _) =>
            {
                if (button == LevelFilter) _level = index;
                else _order = index;
                button.Content = options[index] + " ▾";
                _page = 0;
                LoadPage();
            };
            popup.Items.Add(item);
        }
        popup.IsOpen = true;
    }

    private void Reset(object sender, RoutedEventArgs e)
    {
        _page = _order = _level = 0;
        _wordLanguage = _grammarLanguage = "";
        Search.Clear();
        LevelFilter.Content = Levels[0] + " ▾";
        LangLabel.Text = LanguageCode.Label("");
        Sort.Content = Orders[0] + " ▾";
        LoadPage();
    }

    private Button ActionButton(string label, string style = "Flat") =>
        new() { Content = label, Style = (Style)FindResource(style), Padding = new Thickness(10,6,10,6) };

    private void AddEditor(Entry current)
    {
        var tools = new DockPanel { Margin = new Thickness(0,10,0,0) };
        var remove = ActionButton("移除");
        DockPanel.SetDock(remove, Dock.Right);
        tools.Children.Add(remove);
        var levels = new UniformGrid { Columns = 3 };
        int chosen = current.Level;
        var note = new TextBox { Text = current.Memo, Style = (Style)FindResource("Entry"),
            MaxLength = 4000, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            MinLines = 2, MaxLines = 6, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        System.Windows.Automation.AutomationProperties.SetName(note, "个人笔记");
        var save = ActionButton("保存", "Action");
        var status = Label("",12,"Muted");
        void Changed()
        {
            save.IsEnabled = _unsaved = chosen != current.Level || note.Text != current.Memo;
            status.Text = save.IsEnabled ? "尚未保存" : "";
        }
        for (int i = 0; i < 3; i++)
        {
            int index = i;
            var radio = new RadioButton { Content = Levels[i+1], Style = (Style)FindResource("Tab"),
                IsChecked = index == chosen };
            radio.Checked += (_, _) => { chosen = index; Changed(); };
            levels.Children.Add(radio);
        }
        tools.Children.Add(new Border { Child = levels, Style = (Style)FindResource("Segmented") });
        Details.Children.Add(tools);
        var bar = new DockPanel { Margin = new Thickness(0,10,0,5) };
        DockPanel.SetDock(save, Dock.Right);
        bar.Children.Add(save);
        bar.Children.Add(Label("个人笔记", 14, "Ink", true));
        Details.Children.Add(bar);
        Details.Children.Add(note);
        Details.Children.Add(status);
        note.TextChanged += (_, _) => Changed();
        Changed();

        save.Click += async (_, _) =>
        {
            string text = note.Text;
            int level = chosen;
            var book = _book;
            if (!await Write(() => book.Edit(current, level, text), status)) return;
            if (current.Level != level) LessonView.RefreshStars();
            current = current with { Level = level, Memo = text };
            _entry = current;
            _dirty = true;
            Changed();
            status.Text = "已保存到本机";
        };
        remove.Click += async (_, _) =>
        {
            if (MessageBox.Show(Window.GetWindow(this), $"移除「{current.Name}」及关联例句和笔记？移除后可在学习本中撤销 10 秒。",
                    "移除收藏", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
            await RemoveEntry(current, status);
        };
    }

    private async Task<bool> Write(Action action, TextBlock status)
    {
        if (_writing) return false;
        int revision = _revision;
        _writing = true;
        IsEnabled = false;
        try
        {
            await Task.Run(action);
            return revision == _revision;
        }
        catch (Exception ex) when (LessonView.StorageError(ex))
        {
            status.Text = ex is InvalidDataException ? ex.Message : "写入失败，请重试。";
            return false;
        }
        finally { _writing = false; IsEnabled = true; }
    }

    internal async Task RemoveEntry(Entry entry, TextBlock status)
    {
        var book = _book;
        Action? restore = null;
        bool ok = await Write(() => restore = book.Delete(entry), status);
        if (restore != null) LessonView.RefreshStars();
        if (!ok) return;
        EndUndo();
        _restore = restore;
        _unsaved = false;
        UndoBar.Visibility = Visibility.Visible;
        UndoMessage.Text = $"已移除「{entry.Name}」";
        _expiry.Start();
        _dirty = true;
        Back();
    }

    private void EndUndo()
    {
        _expiry.Stop();
        _restore = null;
        UndoBar.Visibility = Visibility.Collapsed;
    }

    private async void Undo(object sender, RoutedEventArgs e)
    {
        if (_restore == null) return;
        _expiry.Stop();
        bool restored = false;
        var action = _restore;
        bool ok = await Write(() => { action(); restored = true; }, UndoMessage);
        if (restored) LessonView.RefreshStars();
        if (!ok) { if (_restore != null) _expiry.Start(); return; }
        EndUndo();
        if (_entry == null) LoadPage();
        else _dirty = true;
    }
}
