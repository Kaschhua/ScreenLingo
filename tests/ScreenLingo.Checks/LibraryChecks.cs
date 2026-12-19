using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ScreenLingo.Study;

namespace ScreenLingo.Checks;

internal static partial class Program
{
    private static void CheckLibrary(MainWindow w, Action<string,int,int> save)
    {
        var ui = w.Library;
        var frame = new DispatcherFrame();
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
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
                save("library-empty", 340, 470);
                ui.Close();
                Assert(w.Commit(new ScreenLingo.Desktop.Preferences { Theme="dark", Study=true, HasBasics=true }, null, false) == null, "dark theme");
                Click(w.OpenBook);
                await Ready();
                save("library-dark", 340, 470);
                ui.Close();
                Console.WriteLine("PASS library tabs, details, scroll, fold, empty state, dark and return");
            }
            finally { frame.Continue = false; }
        });
        Dispatcher.PushFrame(frame);
        test.Task.Unwrap().GetAwaiter().GetResult();
    }
}
