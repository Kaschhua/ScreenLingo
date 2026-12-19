using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ScreenLingo.Desktop;
using ScreenLingo.Engine;
using ScreenLingo.Study;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace ScreenLingo.Checks;

internal static partial class Program
{
    private static void CheckLearningDisplay(MainWindow w, FakeEngine engine, ReadingSession session,
        Action<string,int,int> save)
    {
        var panel = w.LessonContent;
        var grammar = panel.BasicGrammarExpander;
        var words = panel.BasicWordExpander;
        static int Examples(StackPanel rows) => rows.Children.OfType<Border>()
            .Count(border => border.Child is StackPanel pair && pair.Children.OfType<TextBlock>().Count() == 2);
        static void Toggle(Expander expander)
        {
            expander.ApplyTemplate();
            var button = (ToggleButton)expander.Template.FindName("HeaderSite", expander);
            button.SetCurrentValue(ToggleButton.IsCheckedProperty, !expander.IsExpanded);
        }
        Assert(Examples(panel.GrammarRows) == 2 && grammar.Visibility == Visibility.Collapsed &&
            words.Visibility == Visibility.Collapsed && panel.Original.Inlines.Count > 1, "beginner shows both examples and ruby");
        var level = new Preferences { HasBasics = true, Study = true, Theme = "light" };
        Assert(w.Commit(level, null, false) == null && session.Notes == Details && session.HasBasics &&
            w.Chinese.Text == Sample.Zh && panel.Original.Inlines.Count > 1, "level preserves translation and readings");
        Assert(grammar.Header.ToString() == "基础语法（1）" && words.Header.ToString() == "基础词汇（1）"
            && !grammar.IsExpanded && !words.IsExpanded && Examples(panel.GrammarRows) == 1
            && Examples(panel.BasicGrammarRows) == 1, "split level and count");
        save("learning-folded", 440, 920);
        Toggle(grammar);
        Assert(grammar.IsExpanded && !words.IsExpanded, "open only grammar");
        Toggle(words);
        Assert(words.IsExpanded && grammar.IsExpanded, "expand both through template");
        save("learning-open", 440, 1190);
        var temp = Directory.CreateTempSubdirectory("ScreenLingo-");
        try
        {
            panel.Book = new StudyBook(Path.Combine(temp.FullName, "study.db"));
            panel.Book.Save(Bookmark.For(Sample, Details.Words[1]));
            var frame = new DispatcherFrame();
            var test = panel.Dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    foreach (var rows in new[] { panel.BasicWordRows, panel.GrammarRows })
                    {
                        var button = rows.Children.OfType<DockPanel>().First().Children.OfType<Button>().Single();
                        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        for (int i = 0; i < 250 && !Equals(button.Content, "★"); i++) await Task.Delay(20);
                        Assert(Equals(button.Content, "★") && !button.IsEnabled, "bookmark click");
                    }
                }
                finally { frame.Continue = false; }
            });
            Dispatcher.PushFrame(frame);
            test.Task.Unwrap().GetAwaiter().GetResult();
            Assert(panel.Book.Lookup([Bookmark.For(Sample, Details.Words[0]), Bookmark.For(Sample, Details.Grammar[0])])
                .All(x => x == BookmarkState.Saved), "bookmark UI stored correct examples");
            save("study-book", 440, 1250);
            CheckLibrary(w, save);
            Console.WriteLine("PASS grammar and basic word star buttons");
        }
        finally { panel.Book = StudyBook.Local; temp.Delete(true); }
        Assert(w.Commit(level with { Theme = "dark", TextSize = 28 }, null, false) == null
            && grammar.IsExpanded && words.IsExpanded, "appearance preserves state");
        save("learning-narrow", 340, 1050);
        Toggle(grammar);
        Assert(!grammar.IsExpanded && words.IsExpanded, "collapse independently");
        Assert(engine.Requests == 1 && engine.Explanations == 1, "no new provider calls on fold or setting");

        var allBasic = Details with
        {
            Grammar = [Details.Grammar[1]], Words = [Details.Words[0]]
        };
        engine.Explain = () => System.Threading.Tasks.Task.FromResult(allBasic);
        session.TranslateAsync([1], DateTime.Now).GetAwaiter().GetResult();
        Assert(!grammar.IsExpanded && !words.IsExpanded && grammar.Visibility == Visibility.Visible
            && words.Visibility == Visibility.Visible && panel.GrammarTitle.Visibility == Visibility.Collapsed
            && panel.WordTitle.Visibility == Visibility.Collapsed && engine.LastLevel == true
            && engine.Requests == 2 && engine.Explanations == 2, "new result resets both, all-basic reachable");
        Toggle(grammar);
        Assert(grammar.IsExpanded && Examples(panel.BasicGrammarRows) == 1, "all-basic example accessible");
        Assert(w.Commit(level with { HasBasics = false }, null, false) == null && !grammar.IsExpanded
            && grammar.Visibility == Visibility.Collapsed && Examples(panel.GrammarRows) == 1
            && engine.Requests == 2 && engine.Explanations == 2, "beginner redisplays without reload");
        var fallback = Details with
        {
            Grammar = [Details.Grammar[0] with { ExampleZh = "", Level = "unsure" }], Words = []
        };
        panel.Present(Sample, fallback, true);
        Assert(Examples(panel.GrammarRows) == 0 && panel.GrammarTitle.Visibility == Visibility.Visible
            && grammar.Visibility == Visibility.Collapsed && panel.WordSection.Visibility == Visibility.Collapsed,
            "invalid level visible and incomplete pair omitted");
        panel.Present(Sample, allBasic);
        Console.WriteLine("PASS grammar examples, level toggles, independent expanders, new results and local-only changes");
    }
}
