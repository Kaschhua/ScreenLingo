using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenLingo.Capture;
using ScreenLingo.Desktop;
using ScreenLingo.Engine;
using ScreenLingo.Study;
using ScreenLingo.Views;

namespace ScreenLingo.Checks;

internal static partial class Program
{
    internal const string PairsJson = """
        {"sentences":[
          {"source":"雨が降りそうです。","zh":"看样子要下雨了。","lang":"ja"},
          {"source":"傘を持っていきましょう。","zh":"我们带把伞走吧。","lang":"ja"},
          {"source":"駅まで歩いても、十分しかかかりません。","zh":"即使步行去车站，也只要十分钟。","lang":"ja"}]}
        """;

    internal const string NotesJson = """
        {"lessons":[
          {"id":3,"segments":[],"grammar":[{"quote":"十分しかかかりません","pattern":"しか～ない","note":"和否定形式连用，强调只需要十分钟。","example":"財布には百円しかない。","exampleZh":"钱包里只有一百日元。","level":"focus"}],"words":[]},
          {"id":1,"segments":[{"text":"雨","reading":"あめ"},{"text":"が","reading":""},{"text":"降","reading":"ふ"},{"text":"りそうです。","reading":""}],"grammar":[{"quote":"降りそうです","pattern":"～そうです","note":"根据眼前的迹象推测快要下雨。","example":"雪が降りそうです。","exampleZh":"看样子要下雪了。","level":"focus"}],"words":[]},
          {"id":2,"segments":[{"text":"傘","reading":"かさ"},{"text":"を","reading":""},{"text":"持","reading":"も"},{"text":"っていきましょう。","reading":""}],
           "grammar":[{"quote":"持っていき","pattern":"～ていく","note":"把伞带到要去的地方，强调离开此处时随身带上。","example":"お弁当を持っていく。","exampleZh":"带上便当去。","level":"focus"},
                      {"quote":"ましょう","pattern":"～ましょう","note":"礼貌地提议一起做某事。","example":"少し休みましょう。","exampleZh":"一起休息一下吧。","level":"basic"}],
           "words":[{"surface":"傘","lemma":"傘","reading":"かさ","pos":"名词","meaning":"伞","level":"basic"}]}]}
        """;

    private static void ParagraphLive()
    {
        const string source = "今日は雨です。傘を持っていこう。";
        var engine = new CodexEngine("ja");
        var result = engine.TranslateAsync(MakeFrame(source, 0), default).GetAwaiter().GetResult();
        Assert(result.Sentences?.Length == 2 && string.Concat(result.Sentences.Select(x => x.Source)) == source, "two sentences");
        var notes = engine.ExplainAsync(result, default).GetAwaiter().GetResult();
        for (int i = 0; i < 2; ++i)
        {
            var pair = result.Sentences![i];
            var lesson = notes.BySentence![i];
            Assert(lesson?.Grammar.Length > 0 && lesson.Grammar.All(g =>
                pair.Source.Contains(g.Quote) && g.Example.Length > 0 && g.ExampleZh.Length > 0), "quoted grammar with examples");
            Console.WriteLine($"{pair.Source} {pair.Zh} {lesson!.Grammar[0].Pattern}");
        }
    }

    private static async Task CheckParagraph()
    {
        var result = ModelOutput.ParseTranslation(PairsJson);
        Assert(result.Sentences?.Length == 3 && result.Zh == "看样子要下雨了。\n我们带把伞走吧。\n即使步行去车站，也只要十分钟。", "pairs in order");
        var notes = ModelOutput.ParseLesson(NotesJson, result);
        Assert(notes.BySentence!.Select(n => n!.Grammar[0].Pattern).SequenceEqual(["～そうです","～ていく","しか～ない"]), "unordered IDs");
        var duplicate = ModelOutput.ParseLesson(NotesJson.Replace("\"id\":3","\"id\":1"), result);
        Assert(duplicate.BySentence is [null, not null, null], "missing and duplicate IDs");
        var partial = ModelOutput.ParseLesson(NotesJson.Replace("十分しかかかりません","降りそうです"), result);
        Assert(partial.BySentence is [not null, not null, null], "reject another sentence's quote");
        var engine = new FakeEngine { Translate = () => Task.FromResult(result), Explain = () => Task.FromResult(partial) };
        engine.Explain = () => engine.Explanations == 1 ? Task.FromResult(partial) : throw new TranslationException("暂不可用");
        var s = new ReadingSession(engine, (_, _) => Task.CompletedTask);
        await s.SwitchAsync(true);
        await s.TranslateAsync([1], DateTime.Now);
        await s.ExplainSentenceAsync(0);
        Assert(engine.Explanations == 2 && s.Notes?.BySentence![0] == partial.BySentence![0] && engine.LastInput == result.Sentences![2], "cached rows");
        engine.Explain = () => throw new TranslationException("本句失败");
        await s.ExplainSentenceAsync(2);
        Assert(s.SentenceError == "本句失败" && s.Notes?.BySentence![0] == partial.BySentence![0], "failure isolated");
        engine.Explain = () => Task.FromResult(notes.BySentence![2]!);
        await s.ExplainSentenceAsync(2);
        Assert(engine.LastInput == result.Sentences![2] && s.Notes!.BySentence!.SequenceEqual([partial.BySentence![0], partial.BySentence[1], notes.BySentence![2]]), "recover only missing ID");

        var longPair = new Translation(new string('あ', 1499), "长句", "ja");
        var longText = result with { Source = longPair.Source + "\n" + Sample.Source, Sentences = [longPair, Sample] };
        engine.Translate = () => Task.FromResult(longText);
        await s.TranslateAsync([2], DateTime.Now);
        Assert(s.Notes?.BySentence is [null,null] && engine.Explanations == 4, "long text on demand");
        var pending = new TaskCompletionSource<Lesson>();
        engine.Explain = () => pending.Task;
        var late = s.ExplainSentenceAsync(1);
        await s.ExplainSentenceAsync(0);
        Assert(engine.LastInput == Sample && engine.Explanations == 5, "one pending row");
        s.Cancel();
        engine.Explain = () => Task.FromResult(Details);
        await s.ExplainSentenceAsync(1);
        await s.SwitchAsync(false);
        await s.SwitchAsync(true);
        pending.SetResult(notes);
        await late;
        Assert(engine.Explanations == 6 && s.Notes!.BySentence![1] == Details, "ignore cancelled analysis and cache completed row");
        Console.WriteLine("PASS paragraph pairing, ID validation, partial retry, long input and cancellation");
    }

    // Exercise the reading UI independently of screen capture, focus and global hotkeys.
    private static void ParagraphDesktop()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var engine = new FakeEngine { Translate = () => Task.FromResult(ModelOutput.ParseTranslation(PairsJson)) };
        var session = new ReadingSession(engine);
        var window = new MainWindow(session) { ShowActivated = false, Topmost = false };
        var folder = Directory.CreateTempSubdirectory("ScreenLingo-reading-");
        window.LessonContent.Book = new StudyBook(Path.Combine(folder.FullName, "study.db"));
        window.LessonContent.Book.Save(Bookmark.For(Sample, Details.Words[1]));
        Exception? failure = null;
        window.Loaded += async (_, _) =>
        {
            try
            {
                await session.TranslateAsync([1], DateTime.Now);
                await Task.Delay(120);
                Assert(window.ParagraphPane.IsVisible && !window.ParagraphTools.IsVisible &&
                    !window.Chinese.IsVisible && engine.Requests == 1 && engine.Explanations == 0,
                    "fresh desktop quick paragraph");
                engine.Explain = () => Task.FromResult(ModelOutput.ParseLesson(NotesJson, session.Result!));
                window.Study.IsChecked = true;
                Assert(window.Commit(new Preferences { Theme="glass", Study=true }, null, false) == null &&
                    window.ResultTools.Child == window.ReadingActions, "switch styles on live result");
                await CheckParagraphDesktop(window, session, engine);
                await CheckBatchDesktop(window, session, engine);
            }
            catch (Exception ex) { failure = ex; }
            finally { app.Shutdown(); }
        };
        app.Run(window);
        folder.Delete(true);
        if (failure != null) throw failure;
    }

    private static async Task CheckParagraphDesktop(MainWindow window, ReadingSession session, FakeEngine engine)
    {
        var result = ModelOutput.ParseTranslation(PairsJson);
        engine.Translate = () => Task.FromResult(result);
        engine.Explain = () => Task.FromResult(ModelOutput.ParseLesson(NotesJson, result));
        window.FixArea.IsChecked = true;
        window.SetRegion(new Region(100, 100, 320, 100));
        await session.TranslateAsync([1], DateTime.Now);
        await Task.Delay(120);
        var view = (LessonView)((Border)window.SentenceRows.Children[0]).Child;
        var height = view.ActualHeight;
        var toggle = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(view.SentenceToggle)!;
        var control = (System.Windows.Automation.Provider.IToggleProvider)toggle;
        control.Toggle();
        await Task.Delay(120);
        Assert(view.Details.IsVisible && view.ActualHeight > height + 80, "expanded without resizing");
        var star = view.GrammarRows.Children.OfType<DockPanel>().First().Children.OfType<Button>().Single();
        star.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (int i = 0; i < 150 && window.BookCount.Text != "2"; ++i) await Task.Delay(20);
        Assert(window.Receipt.IsVisible && window.BookCount.Text == "2", "receipt and updated counter");
        window.UndoSave.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (int i = 0; i < 150 && (window.BookCount.Text != "1" || !star.IsEnabled); ++i) await Task.Delay(20);
        Assert(!window.Receipt.IsVisible && window.BookCount.Text == "1" && star.IsEnabled, "undo restores star");
        Console.WriteLine("PASS desktop bookmark receipt, undo and counter");
        int beforeSwitch = engine.Explanations;
        window.Quick.IsChecked = true;
        await Task.Delay(120);
        Assert(view.Original.IsVisible && view.SentenceZh.IsVisible && !window.Chinese.IsVisible &&
            !view.Details.IsVisible && !view.SentenceToggle.IsVisible && !window.ParagraphTools.IsVisible,
            "desktop quick pairs without lesson controls");
        window.Study.IsChecked = true;
        await Task.Delay(120);
        Assert(view.Details.IsVisible && engine.Explanations == beforeSwitch, "desktop cached lesson restored");
        control.Toggle();
        await Task.Delay(120);
        Assert(!view.Details.IsVisible && Math.Abs(view.ActualHeight - height) < 1, "collapsed without resizing");
        Console.WriteLine("PASS paragraph disclosure in the desktop window at fixed width");
        var notes = ModelOutput.ParseLesson(NotesJson, result).BySentence!;
        engine.Translate = () => Task.FromResult(ModelOutput.ParseTranslation(PairsJson));
        engine.Explain = () => Task.FromResult(engine.LastInput?.Sentences == null
            ? notes[1]! : Lesson.ForParagraph([notes[0],null,notes[2]]));
        int calls = engine.Explanations;
        var recovering = session.TranslateAsync([2],DateTime.Now);
        await Task.Delay(150);
        Assert(window.RetryBanner.IsVisible && window.RetryProgress.Text.Contains("第 2 句") &&
            window.Stop.IsVisible && window.SentenceRows.Children.Count == 3, "retry visible over translation");
        await recovering.WaitAsync(TimeSpan.FromSeconds(3));
        Assert(!window.RetryBanner.IsVisible && session.Notes!.BySentence!.SequenceEqual(notes) &&
            engine.LastInput == result.Sentences![1] && engine.Explanations == calls+2, "real timer and successful recovery");
        recovering = session.TranslateAsync([3],DateTime.Now);
        window.Stop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await recovering.WaitAsync(TimeSpan.FromSeconds(1));
        Assert(!window.RetryBanner.IsVisible && session.LessonError!.Contains("取消") &&
            engine.Explanations == calls+3 && window.Retry.IsVisible, "cancel retry via button");
        Console.WriteLine("PASS desktop retry banner, delay, missing-only recovery and cancel button");
    }

    private static async Task CheckBatchDesktop(MainWindow window, ReadingSession session, FakeEngine engine)
    {
        var lines = Enumerable.Range(1,10).Select(i => Sample with { Zh = $"第 {i} 句" }).ToArray();
        var group = Translation.Group(lines);
        var responses = Enumerable.Range(0,4).Select(_ => new TaskCompletionSource<Lesson>()).ToArray();
        var requests = new System.Collections.Generic.List<Translation>();
        engine.Translate = () => Task.FromResult(group);
        engine.Explain = () =>
        {
            requests.Add(engine.LastInput!);
            return responses[requests.Count-1].Task;
        };
        int images = engine.Requests;
        var task = session.TranslateAsync([4],DateTime.Now);
        Assert(requests.Count == 2 && requests[0].Sentences!.Length == 3 && requests[1].Sentences![0] == lines[3],
            "only two three-sentence requests launched");
        var expected = lines.Select(_ => Details with { }).ToArray();
        responses[1].SetResult(Lesson.ForParagraph(expected[3..6]));
        await Task.Delay(100);
        Assert(requests.Count == 3 && session.Notes!.BySentence![0] == null &&
            ReferenceEquals(session.Notes.BySentence[3],expected[3]) && window.Label.Text.Contains("3 / 10") &&
            window.Progress.Value == 3 && !window.Progress.IsIndeterminate, "publish second batch first");
        var fourth = (LessonView)((Border)window.SentenceRows.Children[3]).Child;
        fourth.SentenceToggle.IsChecked = true;
        responses[2].SetResult(Lesson.ForParagraph(expected[6..9]));
        await Task.Delay(100);
        Assert(requests.Count == 4 && requests[3] == lines[9] && window.Label.Text.Contains("6 / 10") &&
            fourth.Details.IsVisible, "progressive rendering keeps open lesson");
        responses[3].SetResult(expected[9]);
        responses[0].SetResult(Lesson.ForParagraph(expected[..3]));
        await task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert(session.CompletedSentences == 10 && engine.Requests == images+1 && requests.Count == 4 &&
            expected.Select((n,i) => ReferenceEquals(n,session.Notes!.BySentence![i])).All(ok => ok),
            "ordered lessons, no duplicate image or text");
        var stale = new TaskCompletionSource<Lesson>();
        engine.Explain = () => stale.Task;
        int calls = engine.Explanations;
        var cancelled = session.TranslateAsync([5],DateTime.Now);
        session.Cancel();
        await cancelled.WaitAsync(TimeSpan.FromSeconds(1));
        stale.SetResult(Lesson.ForParagraph(expected[..3]));
        await Task.Delay(60);
        Assert(engine.Explanations == calls+2 && session.CompletedSentences == 0 && session.Stage == Work.Idle,
            "cancel both requests and ignore late batches");
        Console.WriteLine("PASS desktop ten-sentence 3+3+3+1, two in flight, progressive out-of-order results and cancellation");
    }

    // Render real WPF content over a synthetic desktop, never a user's screenshot.
    private static void PreviewGlass(MainWindow window, string dir, string name)
    {
        var sky = new LinearGradientBrush { StartPoint = new Point(0,0), EndPoint = new Point(.1,1) };
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(66,81,145),0));
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(172,145,198),.32));
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(255,191,147),.56));
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(83,90,152),.64));
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(33,38,72),1));
        var canvas = new Canvas { Background = sky };
        void Shape(Geometry geometry, Color color) =>
            canvas.Children.Add(new System.Windows.Shapes.Path { Data = geometry, Fill = new SolidColorBrush(color) });
        Shape(new EllipseGeometry(new Point(121,380), 48,48),Color.FromRgb(255,246,204));
        Shape(Geometry.Parse("M0 390 L62 401 127 426 170 421 242 385 311 406 426 380 516 390 684 320 V440H0Z"),
            Color.FromRgb(134,108,157));
        Shape(Geometry.Parse("M0 317 L83 399 125 424 169 435 0 449Z M170 435 L300 381 390 416 531 372 684 400 V440Z"),
            Color.FromRgb(82,79,133));
        Shape(Geometry.Parse("M0 626 L84 603 234 671 396 562 473 595 684 508 V850H0Z"),Color.FromRgb(53,60,109));
        // Snapshot the arranged layout before the preview canvas measures its children.
        int height = (int)Math.Ceiling(window.Shell.ActualHeight);
        var pixels = new RenderTargetBitmap(410,height,96,96,PixelFormats.Pbgra32);
        pixels.Render(window.Shell);
        var live = new Image { Source=pixels, Width=410, Height=height };
        Canvas.SetLeft(live,height < 200 ? 20 : 252);
        Canvas.SetTop(live,20);
        canvas.Children.Add(live);
        File.WriteAllBytes(Path.Combine(dir,name+".png"),Render(canvas,height < 200 ? 450 : 684,height+40));
    }

    private static void CompactDesktop()
    {
        var app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        var pending = new TaskCompletionSource<Lesson>();
        var engine = new FakeEngine { Explain=()=>pending.Task };
        var session = new ReadingSession(engine);
        var w = new MainWindow(session) { Width=374, ShowActivated=false, Topmost=false };
        void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Escape() => w.RaiseEvent(new System.Windows.Input.KeyEventArgs(
            System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!, 0,
            System.Windows.Input.Key.Escape) { RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent });
        Exception? error=null;
        w.ContentRendered += Run;
        async void Run(object? sender, EventArgs e)
        {
            w.ContentRendered -= Run;
            try
            {
                w.Compact.IsChecked=true;
                await Task.Delay(350);
                double top=w.Top, toolbar=w.ActualHeight;
                Assert(!w.ToggleResult.IsVisible,"empty compact controls");
                await session.TranslateAsync([1],DateTime.Now);
                await Task.Delay(400);
                Assert(w.ToggleResult.IsVisible && w.ResultArrow.Angle==180 && w.ActualHeight>toolbar+20,"compact result");
                Point ButtonCenter() => w.ToggleResult.PointToScreen(new Point(16,16));
                var center=ButtonCenter();
                w.Study.IsChecked=true;
                await Task.Delay(100);
                Assert(ButtonCenter()==center,"stable button during explanation");
                Click(w.ToggleResult);
                await Task.Delay(350);
                Assert(ButtonCenter()==center,"stable folded button");
                Assert(w.Settings.TranslatePoint(new Point(w.Settings.ActualWidth,0),w).X<=w.ActualWidth &&
                    w.Go.ActualWidth>=w.GoLabel.ActualWidth+26, "buttons fit while busy and folded");
                pending.SetResult(Details);
                await Task.Delay(500);
                Assert(w.ToggleResult.IsVisible && w.ResultArrow.Angle==0 && !w.Scroll.IsVisible && session.Notes==Details &&
                    Math.Abs(w.Top-top)<2 && Math.Abs(w.ActualHeight-toolbar)<2,"fold through pending lesson");
                w.Quick.IsChecked=true;
                w.Study.IsChecked=true;
                Assert(w.ToggleResult.IsVisible && w.ResultArrow.Angle==0,"stay folded on mode changes");
                Assert(ButtonCenter()==center,"stable after background explanation");
                Click(w.ToggleResult);
                await Task.Delay(500);
                Assert(ButtonCenter()==center && w.ResultArrow.Angle==180,"same button after expansion");
                Assert(w.Scroll.IsVisible && w.ActualHeight>toolbar+50 && engine.Requests==1 && engine.Explanations==1,"cached lesson");
                Escape();
                Assert(w.ToggleResult.IsVisible && w.ResultArrow.Angle==0,"Esc folds");
                Escape();
                Assert(!w.Scroll.IsVisible,"Esc never reopens");
                w.Quick.IsChecked=true;
                await session.TranslateAsync([2],DateTime.Now);
                await Task.Delay(450);
                Assert(w.ToggleResult.IsVisible && w.ResultArrow.Angle==180 && w.Scroll.IsVisible && engine.Requests==2,"same text opens on next request");
                var wait=new TaskCompletionSource<Translation>();
                engine.Translate=()=>wait.Task;
                var run=session.TranslateAsync([3],DateTime.Now);
                Escape();
                Assert(session.Stage==Work.Idle && w.ToggleResult.IsVisible && w.ResultArrow.Angle==180,"Esc cancels before folding");
                wait.SetResult(Sample);
                await run;
                Click(w.ToggleResult);
                w.Compact.IsChecked=false;
                Assert(w.Scroll.IsVisible && !w.ToggleResult.IsVisible,"full layout");
                Assert(w.Commit(new Preferences {Theme="glass",DarkSoftness=0,DarkTransparency=56},null,false)==null,"enable glass");
                Click(w.ToggleGlass);
                await Task.Delay(200);
                Assert(w.ToggleGlass.IsVisible && w.Resources["FrameNight"] is true && w.Scroll.IsVisible,"live night full");
                w.Compact.IsChecked=true;
                Click(w.ToggleResult);
                Click(w.ToggleGlass);
                await Task.Delay(350);
                Assert(w.Resources["FrameNight"] is false && w.ToggleResult.IsVisible && w.ResultArrow.Angle==0 && !w.Scroll.IsVisible &&
                    w.ToggleGlass.IsVisible && engine.Requests==3,"live light with folded result");
                Console.WriteLine("PASS compact height, top edge, pending lesson, reuse, auto-expand and Esc");
                var title="云海来信 · 第一章 在初夏的雨中相遇";
                Assert(w.SaveReading(new(title+"\n备注",true))==null,"save context");
                await Task.Delay(150);
                Assert(w.ReadingButton.IsVisible && w.ReadingButton.ActualWidth>45 && w.ReadingTitle.ActualWidth>12 &&
                    w.ReadingButton.ToolTip.ToString()!.Contains(title) && !w.Scroll.IsVisible && engine.Requests==3,"compact title and folded state");
                Assert(w.SaveReading(new(title+"\n备注",false))==null && w.ReadingButton.ToolTip.ToString()!.Contains("已停用"),"disable context");
                Assert(w.SaveReading(new())==null && w.ReadingTitle.Text=="阅读背景","clear context");
            }
            catch (Exception ex) { error=ex; }
            finally { w.Close(); app.Shutdown(); }
        }
        app.Run(w);
        if (error!=null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    private static void CheckParagraphView(string dir)
    {
        var result = ModelOutput.ParseTranslation(PairsJson);
        var notes = ModelOutput.ParseLesson(NotesJson, result);
        var pending = new TaskCompletionSource<Lesson>();
        var engine = new FakeEngine { Translate = () => Task.FromResult(result), Explain = () => pending.Task };
        var pause = new TaskCompletionSource();
        var s = new ReadingSession(engine, (_, _) => pause.Task);
        var w = new MainWindow(s);
        void Save(string file, int width, int height) =>
            File.WriteAllBytes(Path.Combine(dir, file+".png"), Render((FrameworkElement)w.Content, width, height));
        LessonView Row(int index) => (LessonView)((Border)w.SentenceRows.Children[index]).Child;
        w.FixArea.IsChecked = true;
        w.SetRegion(new Region(100,100,780,160));
        s.TranslateAsync([1],DateTime.Now).GetAwaiter().GetResult();
        void CheckQuickRows()
        {
            Assert(w.ParagraphPane.Visibility == Visibility.Visible && w.SentenceRows.Children.Count == 3 &&
                w.Chinese.Visibility == Visibility.Collapsed && w.ParagraphTools.Visibility == Visibility.Collapsed &&
                w.NotesPane.Visibility == Visibility.Collapsed, "one quick paragraph, no study tools");
            for (int i = 0; i < 3; i++)
            {
                var pair = result.Sentences![i];
                var row = Row(i);
                Assert(row.Original.Inlines.FirstInline is System.Windows.Documents.Run source && source.Text == pair.Source &&
                    row.SentenceZh.Text == pair.Zh &&
                    row.NumberLabel.Text == (i+1).ToString("D2") && row.SentenceToggle.Visibility == Visibility.Collapsed &&
                    row.Details.Visibility == Visibility.Collapsed, $"quick row {i}, {row.Original.Inlines.Count} inlines, {row.NumberLabel.Text}, {row.SentenceZh.Text}, {row.SentenceToggle.Visibility}, {row.Details.Visibility}");
            }
        }
        CheckQuickRows();
        Assert(w.Chinese.Text == result.Zh && engine.Requests == 1 && engine.Explanations == 0, "quick only");
        Save("paragraph-quick",456,630);
        w.FixArea.IsChecked = false;
        CheckQuickRows();
        Save("free-quick",462,645);
        w.FixArea.IsChecked = true;
        Save("paragraph-quick-narrow",340,570);
        w.Study.IsChecked = true;
        Assert(w.SentenceRows.Children.Count == 3 && w.Chinese.Visibility == Visibility.Collapsed &&
            w.NotesPane.Visibility == Visibility.Collapsed, "no duplicated full text");
        for (int i = 0; i < 3; i++)
            Assert(Row(i).Details.Visibility == Visibility.Collapsed && Row(i).SentenceZh.Text == result.Sentences![i].Zh,
                "collapsed pairs during generation");
        Row(1).SentenceToggle.IsChecked = true;
        w.Quick.IsChecked = true;
        CheckQuickRows();
        pending.SetResult(notes);
        CheckQuickRows();
        w.Study.IsChecked = true;
        Assert(w.ParagraphTools.Visibility == Visibility.Visible && w.ParagraphReadings.IsChecked == true &&
            Row(1).SentenceToggle.Visibility == Visibility.Visible && Row(1).ShowReadings.IsChecked == true,
            "study controls and reading preference restored");
        Assert(Row(1).GrammarRows.Children.Count > 0 && Row(1).Details.Visibility == Visibility.Visible &&
            Row(0).Details.Visibility == Visibility.Collapsed, "keep expansion and render background response");
        Row(1).SentenceToggle.IsChecked = false;
        Save("paragraph",468,642);
        Assert(w.Commit(new Preferences { Theme="light", Study=true, FixedSelection=true }, null, false) == null, "light theme");
        Row(0).SentenceToggle.IsChecked = true;
        Save("dusk-reading",446,770);
        var floating = new Preferences { Theme="glass", Study=true, FixedSelection=true };
        Assert(w.Commit(floating, null, false) == null, "switch to glass");
        Save("floating-reading",410,793);
        w.ToggleGlass.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Save("night-glass-full",410,793);
        Assert(w.Resources["FrameNight"] is true && w.ToggleGlass.Visibility==Visibility.Visible &&
            Row(0).Details.Visibility==Visibility.Visible, "switch to night glass on active lesson");
        w.ToggleGlass.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(w.Shell.Background is DrawingBrush && w.ResultTools.Child == w.ReadingActions &&
            w.TitleBar.Background == null && w.ToolCard.Background == null && w.WelcomeCard.Background == null &&
            w.FooterCard.Background == null && w.FooterCard.Visibility == Visibility.Visible, "one continuous glass surface");
        Assert(Row(0).Details.Visibility == Visibility.Visible &&
            engine.Requests == 1 && engine.Explanations == 1, "preserve lesson and do not send more requests");
        PreviewGlass(w,dir,"floating-scene");
        var originalRow = Row(0);
        double height = w.Scroll.ActualHeight;
        w.Compact.IsChecked = true;
        w.ToggleGlass.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Save("night-glass-compact",374,793);
        Assert(w.SaveReading(new("财经新闻",true))==null,"freeform context");
        Save("reading-title",374,240);
        w.SaveReading(new());
        // Restore the injected fake before any further test translation.
        s.ChangeBackground(engine,engine);
        Assert(w.Resources["FrameNight"] is true && Row(0)==originalRow && engine.Requests==1 && engine.Explanations==1,
            "compact night glass retains cached lesson");
        w.ToggleGlass.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Save("compact-glass",410,793);
        Assert(w.Shell.Background is SolidColorBrush { Color.A: 0 } && w.FloatingStatus.Child == w.ReadingActions &&
            w.SingleCard.Background is DrawingBrush, "compact glass keeps individual reading cards");
        Assert(w.Scroll.ActualHeight > height + 80 && w.BrandRow.Visibility == Visibility.Collapsed &&
            w.FooterCard.Visibility == Visibility.Collapsed && w.CompactSlot.Child == w.ReaderButtons &&
            Row(0) == originalRow && Row(0).Details.Visibility == Visibility.Visible, "compact gains space without replacing sentence");
        Assert(w.Commit(floating with { Theme="light" },null,false)==null, "light compact");
        Save("compact-reading",446,770);
        Save("compact-expanded",410,650);
        Assert(w.ToggleGlass.Visibility==Visibility.Collapsed,"hide glass switch in opaque themes");
        Assert(w.Compact.IsChecked == true && w.Landscape.Visibility == Visibility.Collapsed &&
            w.FloatingStatus.Child == w.ReadingActions, "compact independent of glass");
        w.ToggleResult.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Save("compact-folded",410,160);
        Assert(w.Settings.TranslatePoint(new Point(w.Settings.ActualWidth,0),w.ReaderPage).X<=410,"settings stays in toolbar");
        Assert(w.Scroll.Visibility==Visibility.Collapsed && w.ToggleResult.Visibility==Visibility.Visible &&
            w.FloatingStatus.Visibility==Visibility.Collapsed,"hide all reading actions");
        w.ToggleResult.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(Row(0)==originalRow && Row(0).Details.Visibility==Visibility.Visible,"preserve expanded paragraph");
        w.ToggleResult.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        w.Compact.IsChecked = false;
        Assert(w.BrandSlot.Child == w.ReaderButtons && w.Landscape.Visibility == Visibility.Visible &&
            w.FooterCard.Visibility == Visibility.Visible && Row(0).Details.Visibility == Visibility.Visible &&
            engine.Requests == 1 && engine.Explanations == 1, "restore full view without translation");
        Assert(w.Commit(floating with { MistTransparency=85 },null,false)==null, "transparent glass");
        Save("floating-narrow",345,792);
        double Top(FrameworkElement e) => e.TranslatePoint(new Point(),w.ReaderPage).Y;
        Assert(Top(w.Go) >= Top(w.Study) + w.Study.ActualHeight && Top(w.FixArea) < Top(w.Go) &&
            Grid.GetColumn(w.ModePill) == 1 && Top(w.Go) < Top(w.SentenceRows) &&
            Top(Row(0).SentenceZh) < Top(Row(0).Original), "mode row, action button and bilingual cards");
        Row(0).SentenceToggle.IsChecked = false;
        Row(1).SentenceToggle.IsChecked = true;
        Assert(w.Commit(new Preferences { Theme="dark", TextSize=20, Study=true, HasBasics=true }, null, false) == null,
            "theme and level");
        Assert(w.ResultTools.Child == w.ReadingActions && w.SingleCard.Background.Opacity == 1, "return to opaque");
        Assert(Row(1).BasicGrammarExpander.Visibility == Visibility.Visible && !Row(1).BasicGrammarExpander.IsExpanded &&
            Row(1).Details.Visibility == Visibility.Visible, "nested disclosure");
        Save("paragraph-open",470,940);
        Assert(Row(1).Details.ActualHeight > 80, "expanded analysis takes layout space");
        Save("paragraph-narrow",340,570);
        w.Quick.IsChecked = true;
        CheckQuickRows();
        w.Study.IsChecked = true;
        Assert(Row(1).Details.Visibility == Visibility.Visible && engine.Explanations == 1, "restore cached open sentence");
        w.ParagraphReadings.IsChecked = false;
        w.ParagraphReadings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Row(0).SentenceToggle.IsChecked = true;
        Assert(Row(1).ShowReadings.IsChecked == false && Row(0).ShowReadings.IsChecked == false &&
            Row(0).Details.Visibility == Visibility.Visible && Row(1).Details.Visibility == Visibility.Visible &&
            engine.Explanations == 1 && engine.Requests == 1, "independent local toggles");
        engine.Translate = () => Task.FromResult(ModelOutput.ParseTranslation(PairsJson));
        engine.Explain = () => engine.LastInput!.Sentences == null
            ? throw new TranslationException("讲解格式异常。", LessonRetry.Transient)
            : Task.FromResult(ModelOutput.ParseLesson(NotesJson.Replace("\"id\":3","\"id\":7"), result));
        var retry = s.TranslateAsync([2],DateTime.Now);
        Assert(w.RetryBanner.Visibility == Visibility.Visible && w.RetryProgress.Text.Contains("正在重试第 3 句讲解") &&
            w.RetryProgress.Text.Contains("1/3") && w.Stop.Visibility == Visibility.Visible, "visible retry");
        Save("lesson-retry",456,700);
        pause.SetResult();
        retry.GetAwaiter().GetResult();
        Assert(w.RetryBanner.Visibility == Visibility.Collapsed && w.AlertText.Text.Contains("已重试 3 次") &&
            w.Retry.Content.Equals("重试缺失句"), "retry limit feedback");
        Save("lesson-retry-stop",430,685);
        Assert(Row(0).Details.Visibility == Visibility.Collapsed && Row(2).LoadSentence.Visibility == Visibility.Visible,
            "fresh result starts folded, missing row offers retry");
        engine.Explain = () => Task.FromResult(notes.BySentence![2]!);
        Row(2).SentenceToggle.IsChecked = true;
        Row(2).LoadSentence.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(Row(2).GrammarRows.Children.Count > 0 && Row(2).SentenceStatus.Visibility == Visibility.Collapsed &&
            Row(2).Details.Visibility == Visibility.Visible, "retry button");
        engine.Translate = () => Task.FromResult(Sample);
        engine.Explain = () => Task.FromResult(Details);
        s.TranslateAsync([3],DateTime.Now).GetAwaiter().GetResult();
        Assert(w.SentenceRows.Children.Count == 0 && w.NotesPane.Visibility == Visibility.Visible, "back to single");
        w.Quick.IsChecked = true;
        Assert(w.Chinese.Visibility == Visibility.Visible && w.Chinese.Text == Sample.Zh &&
            w.NotesPane.Visibility == Visibility.Collapsed && w.ParagraphPane.Visibility == Visibility.Collapsed,
            "single quick translation still Chinese only");
        w.Close();
        Console.WriteLine("PASS quick paired original and translation, no lesson request, single sentence and cached toggles");
        Console.WriteLine("PASS paragraph display, mode switching, independent toggles and manual retry");
    }
}
