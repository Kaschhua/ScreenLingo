using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ScreenLingo.Study;
using ScreenLingo.Engine;

namespace ScreenLingo.Checks;

internal static partial class Program
{
    private static void CheckLibrary(MainWindow w, Action<string,int,int> save)
    {
        var ui = w.Library;
        var frame = new DispatcherFrame();
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        MenuItem[] Choices() => ui.BuildLanguageMenu().Items.Cast<MenuItem>().ToArray();
        async Task Ready()
        {
            for (int i = 0; i < 200 && ui.Notice.Visibility == Visibility.Visible &&
                ui.Status.Text == "正在读取…"; i++) await Task.Delay(15);
            Assert(ui.Notice.Visibility != Visibility.Visible, "book read: " + ui.Status.Text);
        }
        var test = w.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                var book = w.LessonContent.Book;
                book.Save(Bookmark.For(Sample, Details.Grammar[1]));
                save("library-before", 440, 590);
                w.Scroll.ScrollToVerticalOffset(85);
                w.UpdateLayout();
                save("library-scrolled", 440, 590);
                double offset = w.Scroll.VerticalOffset;
                var source = w.Chinese.Text;
                var region = w.AreaText.Text;
                Click(w.OpenBook);
                await Ready();
                Assert(ui.Words.Content.ToString() == "单词   2" && ui.Points.Content.ToString() == "语法   2", "tab counts");
                save("library-words",440,590);
                Click(ui.ManageData);
                var transfer = ui.Transfer;
                for (int i=0;i<250 && transfer.Busy;i++) await Task.Delay(20);
                Assert(transfer.Totals.Text.Contains("2 个单词") && transfer.History.IsEnabled, "transfer totals");
                save("transfer-home",440,780);
                save("transfer-narrow",340,470);
                Click(transfer.History);
                for (int i=0;i<250 && transfer.Busy;i++) await Task.Delay(20);
                Assert(transfer.Files.Children.Count > 0, "daily history");
                Click(transfer.Files.Children.OfType<Button>().First());
                for (int i=0;i<250 && transfer.Busy;i++) await Task.Delay(20);
                Assert(transfer.Preview.Visibility == Visibility.Visible && transfer.Confirm.IsEnabled, "recovery preview");
                transfer.Replace.IsChecked = true;
                transfer.Replace.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for (int i=0;i<250 && transfer.Busy;i++) await Task.Delay(20);
                Assert(transfer.Report.Text.Contains("将替换") && book.Snapshot().Items.Count == 4, "replace preview is read-only");
                save("transfer-replace",340,690);
                ui.Back();
                var backup = System.IO.Path.Combine(book.BackupRoot,"ScreenLingo-Backup-sample.json");
                var sample = book.Snapshot();
                sample.Items[0] = sample.Items[0] with { Level = 2, Memo = "复习日语" };
                sample.Items.Add(sample.Items[0] with { Name = "持つ", Reading = "もつ", Pos = "动词", Meaning = "拿",
                    Examples = [sample.Items[0].Examples[0] with { Fragment = "持っ", Note = "带上" }] });
                StudyBook.SaveJson(backup,sample);
                await transfer.PreviewFile(backup);
                Assert(transfer.Confirm.IsEnabled && transfer.Report.Text.Contains("重复条目 4"), "preview summary");
                save("transfer-merge",440,700);
                StudyBook.SaveJson(backup,book.Snapshot());
                await transfer.PreviewFile(backup);
                await transfer.ApplyPlan();
                Assert(transfer.Imported && transfer.Home.Visibility == Visibility.Visible, "import through view");
                ui.Back();
                await Ready();
                Click(ui.Rows.Children.OfType<Button>().First());
                await Ready();
                save("library-word",340,565);
                var memo = ui.Details.Children.OfType<TextBox>().Single();
                memo.Text = "雨天出门时的随身物品";
                var docks = ui.Details.Children.OfType<DockPanel>().ToArray();
                var levels = (System.Windows.Controls.Primitives.UniformGrid)docks[0].Children.OfType<Border>().Single().Child;
                levels.Children.OfType<RadioButton>().Last().IsChecked = true;
                Click(docks[1].Children.OfType<Button>().Single());
                for (int i=0;i<200 && !ui.IsEnabled;i++) await Task.Delay(15);
                var edited = book.Browse(false,0,new("随身",2)).Entries.Single();
                save("manage-note", 360, 650);
                await ui.RemoveEntry(edited, new TextBlock());
                await Ready();
                Assert(ui.UndoBar.Visibility == Visibility.Visible && book.Browse(false,0).Words == 1, "delete UI");
                save("manage-undo", 340, 480);
                Click(ui.UndoButton);
                for (int i=0;i<200 && !ui.IsEnabled;i++) await Task.Delay(15);
                await Ready();
                Assert(book.Browse(false,0).Words == 2, "undo UI");
                ui.Search.Text = "随身";
                await Task.Delay(350);
                await Ready();
                Assert(ui.Rows.Children.OfType<Button>().Count() == 1, "search note");
                save("manage-search", 340, 480);
                ui.Search.Clear();
                await Task.Delay(350);
                await Ready();
                ui.Points.IsChecked = true;
                ui.Points.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Ready();
                save("library-grammar",440,590);
                Click(ui.Rows.Children.OfType<Button>().Last());
                await Ready();
                save("library-example",440,590);
                Assert(ui.Title.Text == "语法详情" && ui.Details.Children.Count > 1, "grammar detail");
                Click(ui.CloseBook);
                save("library-after",440,590);
                Assert(w.ReaderPage.Visibility == Visibility.Visible && w.Chinese.Text == source && region == w.AreaText.Text &&
                    w.LessonContent.BasicWordExpander.IsExpanded && w.LessonContent.BasicGrammarExpander.IsExpanded &&
                    offset > 0 && Math.Abs(w.Scroll.VerticalOffset - offset) < 1, "reading position restored");
                ui.Open(new StudyBook(System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid()+".db")));
                for (int i = 0; i < 200 && ui.Status.Text == "正在读取…"; i++) await Task.Delay(15);
                Assert(ui.Status.Text == "还没有收藏语法" && Equals(ui.Words.Content, "单词   0"), "empty state");
                Assert(ui.LangFilter.Visibility == Visibility.Collapsed && Choices().Length == 0, "hide empty language filter");
                save("library-empty", 340, 470);
                ui.Close();
                var folder = System.IO.Directory.CreateTempSubdirectory("ScreenLingo-Languages-");
                try
                {
                    var data = new StudyBook(System.IO.Path.Combine(folder.FullName,"study.db"));
                    data.Save(Bookmark.For(new Translation("Hello!","你好！","en"),new Word("Hello","hello","","感叹词","你好")));
                    ui.Words.IsChecked = true;
                    ui.Open(data);
                    await Ready();
                    Assert(ui.LangFilter.Visibility == Visibility.Visible && Choices().Select(i=>i.Header.ToString())
                        .SequenceEqual(["全部语言","英语"]), "English only, no presets");
                    ui.Close();
                    data.Save(Bookmark.For(new Translation("Bonjour !","你好！","fr"),new Word("Bonjour","bonjour","","感叹词","你好")));
                    data.Save(Bookmark.For(Sample,Details.Grammar[0]));
                    ui.Open(data);
                    await Ready();
                    var menu = Choices();
                    Assert(menu.Length == 3 && menu[0].InputGestureText == "2" && menu[2].InputGestureText == "1", "menu counts");
                    menu.Single(i=>Equals(i.Tag,"fr")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    await Ready();
                    Assert(ui.Rows.Children.OfType<Button>().Count() == 1 && ui.LangLabel.Text.Contains("法语"), "select French");
                    ui.Points.IsChecked = true;
                    ui.Points.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Ready();
                    Assert(Choices().Select(i=>i.Header.ToString()).SequenceEqual(["全部语言","日语"]), "independent grammar");
                    ui.Words.IsChecked = true;
                    ui.Words.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Ready();
                    Assert(Choices().Single(i=>i.IsChecked).Tag.Equals("fr"), "remember word language");
                    Click(ui.Rows.Children.OfType<Button>().Single());
                    await Ready();
                    await ui.RemoveEntry(data.Browse(false,0,new(Language:"fr")).Entries.Single(),new TextBlock());
                    await Ready();
                    Assert(Choices().Length == 2 && Choices()[0].IsChecked && ui.Rows.Children.Count > 0, "last deletion resets filter");
                    Click(ui.UndoButton);
                    for (int i=0;i<200 && !ui.IsEnabled;i++) await Task.Delay(15);
                    await Ready();
                    Assert(Choices().Length == 3 && Choices()[0].InputGestureText == "2", "undo restores language");
                    ui.Close();
                    ui.Points.IsChecked = true;
                    Console.WriteLine("PASS dynamic language menu, tabs, delete and undo");
                }
                finally { folder.Delete(true); }
                Assert(w.Commit(new ScreenLingo.Desktop.Preferences { Theme="dark", Study=true, HasBasics=true }, null, false) == null, "dark theme");
                Click(w.OpenBook);
                await Ready();
                save("library-dark", 340, 470);
                Click(ui.ManageData);
                for (int i=0;i<250 && transfer.Busy;i++) await Task.Delay(20);
                save("transfer-dark",365,775);
                ui.Back();
                await Ready();
                ui.Close();
                await CheckMastery(w, save);
                Console.WriteLine("PASS library tabs, details, scroll, fold, empty state, dark and return");
            }
            finally { frame.Continue = false; }
        });
        Dispatcher.PushFrame(frame);
        test.Task.Unwrap().GetAwaiter().GetResult();
    }

    private static async Task CheckMastery(MainWindow w, Action<string,int,int> save)
    {
        var view = w.LessonContent;
        var book = view.Book;
        var grammar = book.Browse(true,0).Entries.Single(x => x.Name == Details.Grammar[0].Pattern);
        book.Edit(grammar, 2, "已掌握");
        var prefs = new ScreenLingo.Desktop.Preferences { Study=true, HasBasics=true, Theme="dark",
            FoldMasteredGrammar=true, FoldMasteredWords=true };
        Assert(w.Commit(prefs,null,false) == null, "apply mastery");
        await view.ReadBookmarksAsync();
        Assert(view.MasteredGrammarExpander.Header.Equals("已掌握的语法（1）") &&
            view.MasteredWordExpander.Header.Equals("已掌握的词汇（1）") &&
            view.GrammarTitle.Visibility == Visibility.Collapsed && view.BasicGrammarRows.Children.Count > 0 &&
            view.BasicWordRows.Children.Count == 0 && view.WordRows.Children.Count > 0 &&
            !view.MasteredWordExpander.IsExpanded && !view.MasteredGrammarExpander.IsExpanded, "mastered takes precedence");
        w.Scroll.ScrollToTop();
        view.BasicGrammarExpander.IsExpanded = false;
        save("mastery-folded",440,900);
        view.MasteredGrammarExpander.IsExpanded = view.MasteredWordExpander.IsExpanded = true;
        view.Present(Sample, Details, prefs);
        await view.ReadBookmarksAsync();
        Assert(view.MasteredGrammarExpander.IsExpanded && view.MasteredWordExpander.IsExpanded &&
            view.MasteredGrammarRows.Children.OfType<Border>().Any(), "manual open and grammar example");
        save("mastery-expanded",360,1180);
        view.Present(Sample, Details, prefs with { FoldMasteredWords=false });
        Assert(view.BasicWordRows.Children.Count > 0 && view.MasteredWordRows.Children.Count == 0 &&
            view.MasteredGrammarRows.Children.Count > 0, "grammar only");
        view.Present(Sample, Details, prefs with { FoldMasteredGrammar=false, HasBasics=false });
        Assert(view.MasteredWordRows.Children.Count > 0 && view.MasteredGrammarRows.Children.Count == 0 &&
            view.GrammarRows.Children.OfType<DockPanel>().Count() == 2, "words only for beginner");
        var word = book.Browse(false,0,new(Level:2)).Entries.Single();
        var restore = book.Delete(word);
        await view.ReadBookmarksAsync();
        Assert(view.MasteredWordRows.Children.Count == 0, "delete unfolds");
        restore();
        await view.ReadBookmarksAsync();
        Assert(view.MasteredWordRows.Children.Count > 0, "undo refolds");
        book.Edit(word,1,"熟悉");
        await view.ReadBookmarksAsync();
        Assert(view.MasteredWordRows.Children.Count == 0, "familiar stays visible");
        var fresh = new ScreenLingo.Views.LessonView { Book = book };
        w.SentenceRows.Children.Add(new Border { Child = fresh });
        var next = Sample with { Source = "明日は雨が降りそうです。", Zh = "明天好像要下雨。" };
        fresh.AsSentence(2,next);
        fresh.Present(next,new Lesson([], [Details.Grammar[0]], []),prefs);
        await fresh.ReadBookmarksAsync();
        var star = fresh.MasteredGrammarRows.Children.OfType<DockPanel>().Single().Children.OfType<Button>().Single();
        Assert(star.Content.ToString()!.Contains("追加例句") && fresh.GrammarSection.Visibility == Visibility.Visible,
            "new sentence can append a mastered grammar example");
        w.SentenceRows.Children.Clear();
        Assert(w.Commit(prefs with { FoldMasteredGrammar=false,FoldMasteredWords=false },null,false) == null, "restore defaults");
        view.BasicGrammarExpander.IsExpanded = view.BasicWordExpander.IsExpanded = true;
        Console.WriteLine("PASS mastery groups, fallback, delete, undo, paragraph and manual expansion");
    }
}
