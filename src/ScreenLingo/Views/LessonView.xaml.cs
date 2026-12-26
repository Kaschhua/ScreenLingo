using System;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using ScreenLingo.Engine;
using ScreenLingo.Desktop;
using ScreenLingo.Study;

namespace ScreenLingo.Views;

public partial class LessonView : UserControl
{
    private static readonly FontFamily Japanese = new("Yu Gothic UI, Meiryo, Microsoft YaHei UI");
    private Brush Accent => (Brush)FindResource("Accent");
    private Brush Muted => (Brush)FindResource("Muted");
    private string _source = "";
    private Segment[] _segments = [];
    private Translation? _translation;
    private Lesson? _lesson;
    private bool _hasBasics;

    public LessonView()
    {
        InitializeComponent();
        Loaded += (_, _) => { Saved += RefreshRelated; BookChanged += RefreshBookmarks; RefreshBookmarks(); };
        Unloaded += (_, _) => { Saved -= RefreshRelated; BookChanged -= RefreshBookmarks; _generation++; };
    }

    public void SetSize(int size)
    {
        FontSize = Math.Max(13, size - 5);
        Original.FontSize = Math.Max(14, size - 4);
        SentenceZh.FontSize = size;
    }

    internal void AsSentence(int number, Translation pair)
    {
        OriginalTitle.Visibility = Visibility.Collapsed;
        IndexBadge.Visibility = SentenceZh.Visibility = Visibility.Visible;
        NumberLabel.Text = number.ToString("D2");
        SentenceZh.Text = pair.Zh;
        System.Windows.Automation.AutomationProperties.SetName(SentenceToggle,
            $"第 {number} 句，展开或收起讲解。{pair.Source} {pair.Zh}");
        Details.Visibility = Visibility.Collapsed;
        Inset.Margin = new Thickness(12,0,12,12);
    }

    internal void SetSentenceMode(bool study)
    {
        // Preserve the user's expansion choices when briefly switching to quick reading.
        SentenceToggle.Visibility = study ? Visibility.Visible : Visibility.Collapsed;
        Pair.Margin = new Thickness(14,13,study ? 34 : 14,13);
        UpdateDetails();
    }

    private void ToggleSentence(object sender, RoutedEventArgs e)
    {
        UpdateDetails();
        if (Details.Visibility == Visibility.Visible) Motion.Reveal(Inset, 0, -6);
    }

    private void UpdateDetails()
    {
        bool open = SentenceToggle.Visibility == Visibility.Visible && SentenceToggle.IsChecked == true;
        Details.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (Parent is Border card)
            card.SetResourceReference(Border.BorderBrushProperty, open ? "SelectedEdge" : "Line");
    }

    internal void UpdateStatus(string? text, bool offerRequest, bool busy)
    {
        SentenceStatus.Visibility = text != null ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Text = text;
        LoadSentence.Visibility = offerRequest ? Visibility.Visible : Visibility.Collapsed;
        LoadSentence.IsEnabled = !busy;
    }

    internal void SetReadings(bool show)
    {
        if (ShowReadings.IsChecked == show) return;
        ShowReadings.IsChecked = show;
        RenderSource();
    }

    internal void Present(Translation translation, Lesson? lesson, Preferences prefs) =>
        Present(translation, lesson, prefs.HasBasics, prefs.FoldMasteredWords, prefs.FoldMasteredGrammar);

    private bool _foldWords, _foldGrammar;
    private bool[] _mastered = [];

    public void Present(Translation translation, Lesson? lesson, bool hasBasics = false,
        bool foldWords = false, bool foldGrammar = false)
    {
        if (!ReferenceEquals(translation, _translation) || !ReferenceEquals(lesson, _lesson))
        {
            _mastered = [];
            MasteredGrammarExpander.IsExpanded = MasteredWordExpander.IsExpanded = false;
        }
        if (!foldWords) MasteredWordExpander.IsExpanded = false;
        if (!foldGrammar) MasteredGrammarExpander.IsExpanded = false;
        _foldWords = foldWords;
        _foldGrammar = foldGrammar;
        // Appearance changes render the same result again. Keep its disclosure state.
        if (!ReferenceEquals(translation, _translation) || !ReferenceEquals(lesson, _lesson) ||
            hasBasics != _hasBasics)
        {
            BasicGrammarExpander.IsExpanded = false;
            BasicWordExpander.IsExpanded = false;
        }
        _translation = translation;
        _lesson = lesson;
        _hasBasics = hasBasics;

        _source = translation.Source;
        bool japanese = translation.Lang is "ja" or "mixed";
        Original.FontFamily = japanese ? Japanese : FontFamily;
        Original.Language = XmlLanguage.GetLanguage(japanese ? "ja-JP" : "en-US");

        // A partial or mismatched segmentation must never replace the source.
        _segments = japanese && lesson != null && lesson.Segments.Any(HasReading)
            && string.Concat(lesson.Segments.Select(s => s.Text)) == _source
            ? lesson.Segments : [];
        ShowReadings.Visibility = _segments.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        RenderSource();

        RenderRows(translation, lesson);
        if (IndexBadge.Visibility != Visibility.Visible)
            Details.Visibility = lesson != null && (lesson.Grammar.Length > 0 || lesson.Words.Length > 0)
                ? Visibility.Visible : Visibility.Collapsed;
        RefreshBookmarks();
    }

    private void RenderRows(Translation translation, Lesson? lesson)
    {
        GrammarRows.Children.Clear();
        _buttons.Clear();
        WordRows.Children.Clear();
        BasicGrammarRows.Children.Clear();
        BasicWordRows.Children.Clear();
        MasteredGrammarRows.Children.Clear();
        MasteredWordRows.Children.Clear();
        int basicGrammar = 0, basicWords = 0, knownGrammar = 0, knownWords = 0;
        // Bookmark buttons are registered in lesson order, independent of visual grouping.
        bool Known() => _buttons.Count < _mastered.Length && _mastered[_buttons.Count];
        if (lesson != null)
        {
            foreach (var point in lesson.Grammar)
            {
                var heading = Heading(point.Pattern);
                if (point.Quote != point.Pattern && !string.IsNullOrWhiteSpace(point.Quote))
                    heading.Inlines.Add(new Run($"　「{point.Quote}」") { Foreground = Muted });
                bool known = _foldGrammar && Known();
                if (known) knownGrammar++;
                bool basic = !known && _hasBasics && point.Level == "basic";
                if (basic) basicGrammar++;
                var rows = known ? MasteredGrammarRows : basic ? BasicGrammarRows : GrammarRows;
                AddRow(rows, heading, point.Note, Bookmark.For(translation, point));
                if (!string.IsNullOrWhiteSpace(point.Example) && !string.IsNullOrWhiteSpace(point.ExampleZh))
                    AddExample(rows, point.Example, point.ExampleZh);
            }

            foreach (var word in lesson.Words)
            {
                var heading = Heading(word.Surface);
                if (word.Lemma != word.Surface && !string.IsNullOrWhiteSpace(word.Lemma))
                    heading.Inlines.Add(new Run($" → {word.Lemma}") { FontWeight = FontWeights.SemiBold });
                if (!string.IsNullOrWhiteSpace(word.Reading))
                    heading.Inlines.Add(new Run($"　{word.Reading}") { Foreground = Muted });
                if (!string.IsNullOrWhiteSpace(word.Pos))
                    heading.Inlines.Add(new Run($"　{word.Pos}") { Foreground = Muted });
                bool known = _foldWords && Known();
                if (known) knownWords++;
                bool basic = !known && _hasBasics && word.Level == "basic";
                if (basic) basicWords++;
                AddRow(known ? MasteredWordRows : basic ? BasicWordRows : WordRows, heading, word.Meaning, Bookmark.For(translation, word));
            }
        }
        UpdateSection(GrammarSection, GrammarTitle, GrammarRows, BasicGrammarExpander, MasteredGrammarExpander, "语法", basicGrammar, knownGrammar);
        UpdateSection(WordSection, WordTitle, WordRows, BasicWordExpander, MasteredWordExpander, "词汇", basicWords, knownWords);
        GrammarSection.Margin = new Thickness(0);
        WordSection.Margin = new Thickness(0, GrammarSection.Visibility == Visibility.Visible ? 16 : 0, 0, 0);
    }

    private static void UpdateSection(StackPanel section, TextBlock title, StackPanel rows,
        Expander expander, Expander mastered, string label, int count, int known)
    {
        bool hasRows = rows.Children.Count > 0;
        section.Visibility = hasRows || count + known > 0 ? Visibility.Visible : Visibility.Collapsed;
        title.Visibility = hasRows ? Visibility.Visible : Visibility.Collapsed;
        expander.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        expander.Header = $"基础{label}（{count}）";
        expander.Margin = new Thickness(0, hasRows ? 12 : 0, 0, 0);
        mastered.Visibility = known > 0 ? Visibility.Visible : Visibility.Collapsed;
        mastered.Header = $"已掌握的{label}（{known}）";
        mastered.Margin = new Thickness(0, hasRows || count > 0 ? 10 : 0, 0, 0);
    }

    private void AddExample(StackPanel rows, string example, string translation)
    {
        var pair = new StackPanel();
        pair.Children.Add(new TextBlock
        {
            Text = example, FontFamily = Original.FontFamily, Language = Original.Language,
            TextWrapping = TextWrapping.Wrap
        });
        pair.Children.Add(new TextBlock
        {
            Text = translation, Foreground = Muted, Margin = new Thickness(0, 3, 0, 0),
            TextWrapping = TextWrapping.Wrap
        });
        rows.Children.Add(new Border
        {
            Child = pair, BorderBrush = Accent, BorderThickness = new Thickness(2, 0, 0, 0),
            Padding = new Thickness(10, 0, 0, 0), Margin = new Thickness(0, 8, 0, 0)
        });
    }

    private static bool HasReading(Segment segment) =>
        !string.IsNullOrWhiteSpace(segment.Reading) && segment.Text != segment.Reading &&
        segment.Text.EnumerateRunes().Any(r => r.Value is
            0x3005 or 0x3007 or >= 0x3400 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF or
            >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x323AF);

    private void ToggleReadings(object sender, RoutedEventArgs e) => RenderSource();

    private void RenderSource()
    {
        Original.Inlines.Clear();
        if (_segments.Length == 0 || ShowReadings.IsChecked != true)
        {
            Original.Inlines.Add(new Run(_source));
            return;
        }

        foreach (var segment in _segments)
        {
            if (!HasReading(segment))
            {
                Original.Inlines.Add(new Run(segment.Text));
                continue;
            }

            // Keep each reading and its base together while ordinary runs wrap naturally.
            var ruby = new StackPanel { MaxWidth = 240, Margin = new Thickness(0, 2, 0, 0) };
            ruby.Children.Add(new TextBlock
            {
                Text = segment.Reading, FontSize = Math.Max(11, Original.FontSize * .57), Foreground = Accent,
                TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center
            });
            ruby.Children.Add(new TextBlock
            {
                Text = segment.Text, FontSize = Original.FontSize, FontFamily = Japanese,
                TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center
            });
            Original.Inlines.Add(new InlineUIContainer(ruby) { BaselineAlignment = BaselineAlignment.TextBottom });
        }
    }

    private TextBlock Heading(string text)
    {
        var heading = new TextBlock { TextWrapping = TextWrapping.Wrap };
        heading.Inlines.Add(new Run(text) { Foreground = (Brush)FindResource("LessonAccent"), FontWeight = FontWeights.SemiBold });
        return heading;
    }

    private void AddRow(StackPanel rows, TextBlock heading, string detail, Bookmark item)
    {
        if (rows.Children.Count > 0)
            rows.Children.Add(new Border
            {
                Height = 1, Background = (Brush)FindResource("Line"),
                Margin = new Thickness(0, 10, 0, 0)
            });
        heading.Margin = new Thickness(0, 9, 0, 3);
        var line = new DockPanel();
        var star = CreateBookmarkButton(item);
        DockPanel.SetDock(star, Dock.Right);
        line.Children.Add(star);
        line.Children.Add(heading);
        rows.Children.Add(line);
        rows.Children.Add(new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap });
    }
}
