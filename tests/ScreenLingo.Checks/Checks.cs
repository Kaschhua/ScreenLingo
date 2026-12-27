using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ScreenLingo.Capture;
using ScreenLingo.Engine;
using ScreenLingo.Desktop;
using ScreenLingo.Views;

namespace ScreenLingo.Checks;

internal static partial class Program
{
    private static readonly Translation Sample = new("雨が降りそうなので、傘を持っていこう。", "看起来要下雨了，带把伞去吧。", "ja");
    private static readonly Lesson Details = new(
        [new("雨","あめ"),new("が",""),new("降","ふ"),new("りそうなので、",""),new("傘","かさ"),new("を",""),new("持","も"),new("っていこう。","")],
        [new("降りそう","～そうだ","动词连用形加「そう」，表示看样子很快就要下雨了。",
             "コップが落ちそうだ。","杯子快掉下来了。"),
         new("そうなので","～ので","前半句解释了为什么要带伞。",
             "今日は休みなので、家にいます。","今天休息，所以我待在家里。","basic")],
        [new("傘","傘","かさ","名词","伞","basic"),new("降り","降る","ふる","动词","下（雨、雪）")]);

    private sealed class FakeEngine : ITranslationEngine
    {
        public int Requests, Explanations;
        public Translation? LastInput;
        public bool? LastLevel;
        public byte[]? LastImage;
        public Func<Task<Translation>> Translate = () => Task.FromResult(Sample);
        public Func<Task<Lesson>> Explain = () => Task.FromResult(Details);
        public Task<Translation> TranslateAsync(byte[] png, CancellationToken token) { LastImage = png; Requests++; return Translate(); }
        public Task<Lesson> ExplainAsync(Translation translation, CancellationToken token, bool hasBasics = false)
        {
            LastInput = translation;
            LastLevel = hasBasics;
            Explanations++;
            return Explain();
        }
    }

    static partial void RunChecks(string[] args)
    {
        if (args.Length == 1 && args[0] == "--paragraph-live") { ParagraphLive(); return; }
        if (args.Length == 1 && args[0] == "--lesson-live")
        {
            var sample = new Translation("昨日は休みでしたが、朝からずっと本を読んでおりました。",
                "昨天虽然是休息日，但我从早上开始就一直在看书。", "ja");
            var lesson = new CodexEngine("ja").ExplainAsync(sample, CancellationToken.None, hasBasics: true)
                .GetAwaiter().GetResult();
            Assert(lesson.Grammar.Length > 0 && lesson.Grammar.All(g => g.Example.Length > 0 &&
                g.ExampleZh.Length > 0 && g.Example != sample.Source) && lesson.Words.Length > 0, "live examples");
            foreach (var g in lesson.Grammar) Console.WriteLine(g);
            Console.WriteLine($"PASS CLI grammar: {lesson.Grammar.Length}, words: {lesson.Words.Length}, " +
                $"basic words: {lesson.Words.Count(w => w.Level == "basic")}");
            return;
        }
        if (args.Length == 1 && args[0] == "--service-prompt") { CheckPromptWindow(); return; }
        if (args.Length == 1 && args[0] == "--compact-desktop") { CompactDesktop(); return; }
        if (args.Length == 1 && args[0] == "--selection-desktop") { SelectionDesktop(); return; }
        if (args.Length == 1 && args[0] == "--paragraph-desktop") { ParagraphDesktop(); return; }
        if (args.Length == 1 && args[0] == "--desktop") { Desktop(); return; }
        if (args.Length == 1 && args[0] == "--vault") { CheckVault(); return; }
        if (args.Length == 1 && args[0] == "--connection") { CheckConnection(); return; }
        if (args.Length > 1 || args.Length == 1 && args[0] != "--preview")
            throw new ArgumentException("Use no arguments, --live, --lesson-live, --paragraph-live, --connection, --vault, --service-prompt, --desktop, --selection-desktop, --paragraph-desktop, --compact-desktop or --preview.");
        CheckModels();
        CheckStudyBook();
        CheckTransfer();
        CheckParagraph().GetAwaiter().GetResult();
        CheckRetryCancellation().GetAwaiter().GetResult();
        CheckFrameBounds();
        LessonChecks.Run();
        CheckSession().GetAwaiter().GetResult();
        CheckServicePrompt().GetAwaiter().GetResult();
        ProfileChecks.Run();
        ApiChecks.RunAsync().GetAwaiter().GetResult();
        HotkeyChecks.Run();
        PlacementChecks.Run();
        CheckPreferences();
        CheckPrivacy();
        CheckAgentCli().GetAwaiter().GetResult();
        Console.WriteLine("PASS API request/response, cancellation, provider errors, hotkey swaps, conflicts and preferences");
        if (args.Length == 1) Preview();
    }

    private static async Task CheckAgentCli()
    {
        var agent = new AgentCli("custom", Path.Combine(AppContext.BaseDirectory,"ScreenLingo.Checks.exe"));
        var store = new PreferenceStore(Path.GetFullPath("artifacts/checks/agent-settings.json"));
        store.Save(new Preferences { Agent=agent, LastApi="openai", Reading=new("云海来信\n译名 Alpha-123",true) });
        var restored = store.Load(out var warning);
        Assert(warning == null && restored.Agent == agent && restored.LastApi=="openai", "remember both provider choices");
        Assert(restored.Reading.Enabled && restored.Reading.Summary=="云海来信" &&
            ModelOutput.BackgroundPrefix(restored.Reading with {Enabled=false})=="" &&
            ModelOutput.BackgroundPrefix(new("  \n ",true))=="", "persist and disable background");
        var original=new FakeEngine();
        var neutral=new FakeEngine();
        var next=new FakeEngine();
        var session=new ReadingSession(original);
        await session.TranslateAsync([1],DateTime.Now);
        session.ChangeBackground(next,neutral);
        await session.SwitchAsync(true);
        Assert(neutral.Explanations==1 && next.Explanations==0 && original.Requests==1,"old screenshot never receives new context");
        await session.TranslateAsync([2],DateTime.Now);
        Assert(next.Requests==1 && next.Explanations==1,"new screenshot and lesson share context");
        foreach (var preset in AgentPreset.All)
            Assert(AgentPreset.Match(preset.Id.ToUpperInvariant()+".exe")==preset,"preset matching");
        Assert(AgentPreset.Match("unknown.exe").Id=="custom","unknown fallback");
        Assert(new AgentCli("claude",agent.Executable).Manual=="","ignore legacy adapter path");
        Assert(AgentPreset.Result("opencode","""{"type":"text","part":{"text":"ok"}}""")=="ok","OpenCode event");
        try
        {
            AgentPreset.Result("dsh","""{"type":"final","reason":{"kind":"failed"},"text":"ok"}""");
            throw new Exception("dsh failure accepted");
        }
        catch (System.Text.Json.JsonException) { }
        using (var work=new CodexWorkspace())
        {
            foreach (var id in new[]{"qwen","agy","kimi","opencode","copilot"})
            {
                var start=new System.Diagnostics.ProcessStartInfo(agent.Executable){WorkingDirectory=work.Folder};
                var payload=AgentPreset.Configure(start,id,"test","{}",id=="kimi" ? null : [1,2]);
                Assert(id switch {
                    "kimi" => payload!.Contains("test") && start.ArgumentList.Contains("--stdin"),
                    "qwen" or "agy" => payload!.Contains("AQI=") && start.ArgumentList.Contains("stream-json"),
                    _ => payload==null && start.ArgumentList.Contains(Path.Combine(work.Folder,"input.png"))
                },"preset input "+id);
            }
        }
        var zcode=new AgentCli("zcode"){OverridePath=agent.Executable};
        try { await zcode.Create("ja").TranslateAsync([1],default); throw new Exception("untested preset"); }
        catch (TranslationException ex) { Assert(ex.Message.Contains("验证"),"require test"); }
        var checkedEngine=(zcode with { Verified=zcode.Stamp() }).Create("ja");
        var pair=await checkedEngine.TranslateAsync([1,2],default);
        Assert((await checkedEngine.ExplainAsync(pair,default)).BySentence?.Length==3,"ZCode attachments");
        var dsh=new AgentProcess(new AgentCli("dsh"){OverridePath=agent.Executable},"ja",true);
        Assert(await dsh.CheckHeadless(default),"headless help");
        var jobs=await Task.WhenAll(dsh.TranslateAsync([1,2],default),dsh.TranslateAsync([1,2],default));
        Assert((await dsh.ExplainAsync(jobs[0],default)).BySentence?.Length==3,"dsh events and isolation");
        var engine = restored.Engine();
        var translated = await engine.TranslateAsync([1,2], default);
        var notes = await engine.ExplainAsync(translated,default);
        Assert(notes.BySentence?.Length == 3, "adapter process reads screenshot and lesson input");
        using var cancel = new CancellationTokenSource(200);
        try
        {
            await engine.TranslateAsync([255],cancel.Token).WaitAsync(TimeSpan.FromSeconds(3));
            throw new Exception("adapter ignored cancellation");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        var input = AgentProcess.Input(true,"sample","{}",[1,2]);
        using var message = System.Text.Json.JsonDocument.Parse(input);
        Assert(message.RootElement.GetProperty("message").GetProperty("content")[0].GetProperty("source")
            .GetProperty("data").GetString()=="AQI=", "Claude image payload");
        var output = System.Text.Json.JsonSerializer.Serialize(new { type="result", is_error=false, result=PairsJson });
        Assert(AgentProcess.ClaudeResult("{\"type\":\"system\"}\n"+output)==PairsJson, "Claude output events");
        Console.WriteLine("PASS CLI discovery, preset inputs, simulated dsh/ZCode/custom processes, concurrent requests, lessons and cancellation");
    }

    private static void CheckPreferences()
    {
        string folder = Directory.CreateDirectory(Path.Combine("artifacts","checks")).FullName;
        string path = Path.Combine(folder, "test-preferences.json");
        var store = new PreferenceStore(path);
        File.WriteAllText(path, """{"Reading":{"Title":"旧标题","Notes":"指定译名","Enabled":true}}""");
        var old=store.Load(out var problem);
        Assert(problem==null && old.Reading==new ReadingBackground("旧标题\n指定译名",true),"legacy title and notes");
        store.Save(old);
        Assert(store.Load(out _).Reading==old.Reading,"migration is stable");
        File.WriteAllText(path, """{"Reading":{"Title":"旧标题","Notes":"补充说明","Enabled":false}}""");
        Assert(store.Load(out _).Reading==new ReadingBackground("旧标题\n补充说明",false),"disabled stays disabled");
        var settings = new Preferences { Provider="openai", Theme="dark", FrameStyle="bookmark", TextSize=25,
            Study=true, FixedSelection=true, HasBasics=true, Topmost=false, ShowReadings=false, Language="ja",
            FoldMasteredWords=true, FoldMasteredGrammar=true, CompactMode=true,
            SelectShortcut="Ctrl+Shift+G", TranslateShortcut="Alt+Shift+F4",
            Placement=new SavedPlacement("left", 120, 10, 445, 720, false) };
        store.Save(settings);
        Assert(store.Load(out var warning) == settings && warning == null, "settings round trip");
        Assert(new Preferences() is { Theme:"light", CompactMode:false }, "default light full layout");
        File.WriteAllText(path, """{"Theme":"system","FloatingCards":false}""");
        Assert(store.Load(out warning).Theme is "light" or "dark" && warning == null, "resolve old system theme");
        File.WriteAllText(path, """{"Theme":"dark","FloatingCards":true,"MistTransparency":83,"MistSoftness":42}""");
        var glass = store.Load(out warning);
        Assert(glass is { Theme:"glass", DarkGlass:false, MistTransparency:83, MistSoftness:42, CompactMode:false } && warning == null,
            "legacy glass takes priority");
        store.Save(glass with { Theme="light" });
        Assert(!File.ReadAllText(path).Contains("FloatingCards") && store.Load(out _) == (glass with { Theme="light" }),
            "legacy flag removed, glass parameters retained");
        File.WriteAllText(path, """{"Provider":"deepseek","Language":"ja","Study":true,"Theme":"light"}""");
        var v11 = store.Load(out warning);
        Assert(!v11.FoldMasteredGrammar && !v11.FoldMasteredWords, "old profiles do not fold mastered items");
        Assert(warning == null && !v11.FixedSelection && v11.FrameStyle == "star" && !v11.HasBasics && v11.Study && v11.Provider == "deepseek" && v11.Language == "ja",
            "M1.1 defaults to beginner without provider change");
        Assert((settings with { FrameStyle = "legacy" }).Validate().FrameStyle == "star", "unknown frame style");
        File.WriteAllText(path, "{broken");
        Assert(store.Load(out warning) == new Preferences() && warning != null, "corrupt settings");
        var legacy = new PreferenceStore(path + ".v2-" + Guid.NewGuid().ToString("N"), path);
        File.WriteAllText(path, """{"UseApi":true,"Model":"gpt-4o-mini","Study":true,"Theme":"dark","Language":"ja"}""");
        var migrated = legacy.Load(out warning);
        Assert(warning == null && migrated.Active?.Model == "gpt-4o-mini" && migrated.Active.CredentialTarget == "ScreenLingo/OpenAI"
            && migrated.Theme == "dark" && migrated.Study && migrated.Language == "ja", "legacy migration");
        var custom = new ApiProfile("custom","https://example.org/v1/","vendor/vision","chat");
        var combined = migrated.Select(custom).Select(migrated.DeepSeek with { Protocol = "chat" });
        store.Save(combined);
        Assert(store.Load(out warning) == combined && combined.Custom == custom.Validate() &&
            combined.OpenAI == migrated.OpenAI && combined.Active?.Protocol == "chat", "persist independent profiles");
        foreach (var bad in new[] { settings with { OpenAI = settings.DeepSeek },
            settings with { OpenAI = settings.OpenAI with { Model = "sk-testdummy" } } })
        {
            try { store.Save(bad); throw new Exception("invalid profile persisted"); }
            catch (TranslationException) { }
        }
        Assert(store.Load(out _) == combined && !File.ReadAllText(path).Contains("sk-testdummy"), "invalid write preserved settings");
        var first=ApiProfile.New() with {Name="账号甲",BaseUrl=custom.BaseUrl,Model="vision"};
        var second=ApiProfile.New() with {Name="账号乙",BaseUrl=custom.BaseUrl,Model="vision"};
        store.Save(combined.Select(first).Select(second));
        var loaded=store.Load(out warning);
        Assert(warning==null && loaded.Profiles?.Length==5 && loaded.Active==second.Validate()
            && loaded.For(first.Provider).Name=="账号甲" && loaded.For("custom")==custom.Validate()
            && first.CredentialTarget!=second.CredentialTarget && first.WireProtocol=="chat"
            && (first with {BaseUrl="https://api.deepseek.com/"}).WireProtocol=="responses"
            && (first with {BaseUrl="https://api.openai.com/v1"}).WireProtocol=="responses"
            && (first with {BaseUrl="https://api.openai.com.example/v1"}).WireProtocol=="chat"
            && loaded.RemoveActive().Profiles?.Length==4,"API profile migration, isolation and auto protocol");
        File.WriteAllText(path, """{"Provider":"deepseek","DeepSeek":{"Provider":"custom","BaseUrl":"https://example.org","Model":"vision","Protocol":"chat"}}""");
        Assert(store.Load(out warning) == new Preferences() && warning != null, "provider mismatch");
        store.Save(new Preferences { TextSize=400, TranslateShortcut="Ctrl+Alt+R" });
        Assert(!File.ReadAllText(path).Contains("sk-testdummy") && store.Load(out _).TextSize == 28
            && store.Load(out _).TranslateShortcut == "", "secret, size, shortcuts");
    }

    private static void CheckModels()
    {
        Assert(new Region(-1920,0,1920,1080).Contains(new Region(-500,10,500,100)), "negative bounds");
        Assert(!new Region(-1920,0,1920,1080).Contains(new Region(-500,10,501,100)), "cross-display bounds");
        Assert(!new Region(0,0,1920,1080).Contains(new Region(50,10,0,100)), "empty region");
        try { ModelOutput.ParseTranslation("""{"source":"","zh":"","lang":"other"}"""); throw new Exception("empty translation"); }
        catch (TranslationException) { }
        var parsed = ModelOutput.ParseLesson("""
            {"segments":[{"text":"错误","reading":"ご"}],
             "grammar":[{"quote":"不存在","pattern":"n","note":"n"}],
             "words":[{"surface":"雨","lemma":"雨","reading":"あめ","pos":"名词","meaning":"雨"}]}
            """, Sample);
        Assert(parsed.Segments.Single() == new Segment(Sample.Source, "") && parsed.Grammar.Length == 0 && parsed.Words.Length == 1, "non-matching annotations");
        Assert(CodexEngine.DescribeError("HTTP 429")!.Contains("限流"), "quota");
        Console.WriteLine("PASS geometry, empty OCR, mismatched annotations and diagnostics");
    }

    private static async Task CheckSession()
    {
        var e = new FakeEngine();
        var s = new ReadingSession(e);
        var ts = DateTime.Now;
        await s.SwitchAsync(true);
        await s.SwitchAsync(false);
        Assert(e.Requests == 0 && e.Explanations == 0, "empty study");
        await s.TranslateAsync([1],ts);
        Assert(s.Result == Sample && s.Notes == null && e.Explanations == 0, "quick");
        for(int i=0;i<10;i++) { await s.SwitchAsync(true); await s.SwitchAsync(false); }
        Assert(e.Requests == 1 && e.Explanations == 1 && s.Notes == Details && e.LastLevel == false, "cached beginner study");
        s.HasBasics = true;
        await s.SwitchAsync(true);
        await s.SwitchAsync(false);
        Assert(e.Requests == 1 && e.Explanations == 1 && s.Notes == Details, "level switch keeps cache");
        for (int i=0;i<20;i++) await s.TranslateAsync([2],ts);
        Assert(e.Requests == 21 && e.Explanations == 1 && s.Notes == null, "consecutive translations");

        var slow = new TaskCompletionSource<Translation>();
        e.Translate = () => slow.Task;
        var first = s.TranslateAsync([1],ts);
        e.Translate = () => Task.FromResult(Sample);
        await s.TranslateAsync([2],ts);
        slow.SetResult(new Translation("stale","过期","other"));
        await first;
        Assert(s.Result == Sample, "stale translation");
        var waiting = new TaskCompletionSource<Lesson>();
        e.Explain = () => waiting.Task;
        var late = s.SwitchAsync(true);
        await s.SwitchAsync(false);
        await s.SwitchAsync(true);
        Assert(e.Explanations == 2 && e.LastLevel == true, "pending study reused at new level");
        s.HasBasics = false;
        await s.SwitchAsync(false);
        await s.TranslateAsync([2],ts);
        waiting.SetResult(Details);
        await late;
        Assert(s.Notes == null, "stale explanation");
        e.Explain = () => Task.FromException<Lesson>(new TranslationException("模拟限流"));
        await s.SwitchAsync(true);
        Assert(e.LastLevel == false && s.Result == Sample && s.LessonError == "模拟限流", "recoverable lesson");
        var count = e.Requests;
        e.Explain = () => Task.FromResult(Details);
        s.HasBasics = true;
        await s.RetryAsync();
        Assert(e.LastLevel == true && e.Requests == count && s.Notes == Details && s.LessonError == null, "text-only retry");
        e.Translate = () => Task.FromException<Translation>(new TranslationException("模拟断网"));
        await s.TranslateAsync([3],ts);
        Assert(s.CanRetryImage && s.Error != null, "retain failed snapshot");
        e.Translate = () => Task.FromResult(Sample);
        await s.RetryAsync();
        Assert(!s.CanRetryImage && s.Error == null && s.ResultTime == ts, "snapshot retry");
        var abandoned = new TaskCompletionSource<Translation>();
        e.Translate = () => abandoned.Task;
        var flight = s.TranslateAsync([1],ts);
        s.Cancel();
        abandoned.SetResult(new Translation("stale","过期","other"));
        await flight;
        Assert(s.Stage == Work.Idle && s.Result == Sample, "late after cancel");
        s.Clear();
        Assert(s.Result == null && s.Notes == null && !s.CanRetryImage,"clear");
        var replaced = new TaskCompletionSource<Translation>();
        e.Translate = () => replaced.Task;
        var pending = s.TranslateAsync([2],ts);
        s.ChangeEngine(new FakeEngine());
        replaced.SetResult(Sample);
        await pending;
        Assert(s.Result == null && s.Notes == null && !s.CanRetryImage, "provider switch drops late results");
        Console.WriteLine("PASS 20 reads, 10 switches, cancellation, stale results, cached lesson and independent retries");
    }

    private static void CheckSampleButton(string dir, bool wrong=false)
    {
        using var client = ApiChecks.SampleClient(SettingsWindow.SampleImage("ja","3267"),wrong);
        var dialog = new SettingsWindow(new Preferences { Provider = "deepseek", Theme = "light", Language = "ja" },
            (_, _, _) => throw new Exception("test cannot save"), _ => false, client) { SampleCode=()=>"3267" };
        File.WriteAllBytes(Path.Combine(dir, "deepseek-setup.png"), Render((FrameworkElement)dialog.Content,522,695));
        var frame = new DispatcherFrame();
        var check = dialog.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                dialog.Secret.Password = "settings-test";
                dialog.Model.Text="";
                dialog.Fetch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for (int i=0; i<250 && !dialog.Save.IsEnabled; i++) await Task.Delay(20);
                Assert(dialog.Models.Items.Count==2 && dialog.Model.Text=="","filter models without auto-select");
                dialog.Models.SelectedIndex=1;
                Assert(dialog.Model.Text=="deepseek-flash","choose model");
                dialog.Test.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for (int i = 0; i < 250 && !dialog.Save.IsEnabled; i++) await Task.Delay(20);
                Assert(dialog.Save.IsEnabled && dialog.TestMessage.Text.Contains(wrong ? "未通过图片识别" : "晴天时为3267日元。"), "sample request via settings");
                dialog.Chat.IsChecked = true;
                Assert(dialog.TestMessage.Visibility == Visibility.Collapsed && dialog.TestMessage.Text == "", "clear stale test result");
            }
            finally { frame.Continue = false; }
        });
        Dispatcher.PushFrame(frame);
        check.Task.Unwrap().GetAwaiter().GetResult();
        dialog.Close();
        if (!wrong) CheckSampleButton(dir,true);
        else Console.WriteLine("PASS API model selection, valid and incorrect sample codes, mock HTTP and protocol change");
    }

    private static void Preview()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var engine = new FakeEngine();
        var s = new ReadingSession(engine);
        var w = new MainWindow(s);
        string dir = Directory.CreateDirectory(Path.Combine("artifacts", "checks")).FullName;
        void Save(string name, int width, int height) =>
            File.WriteAllBytes(Path.Combine(dir, name+".png"), Render((FrameworkElement)w.Content,width,height));
        Save("start",416,535);
        foreach (string theme in new[] { "light", "dark" })
        {
            var prompt = new ServicePrompt(theme == "light" ? "未检测到 Codex CLI，请安装或浏览选择程序。"
                : "当前 API 配置没有可用的密钥，请在「翻译服务」中填写并保存。", theme, false);
            var panel = (FrameworkElement)prompt.Content;
            panel.Measure(new Size(380,double.PositiveInfinity));
            File.WriteAllBytes(Path.Combine(dir, "service-" + theme + ".png"),Render(panel,380,(int)Math.Ceiling(panel.DesiredSize.Height)));
            prompt.Close();
        }
        Assert(w.Icon != null && w.BrandLogo.Source is BitmapSource { PixelWidth: 1024 } &&
            w.CaptionLogo.Visibility == Visibility.Collapsed, "main brand");
        using (var stream = Application.GetResourceStream(new Uri("/ScreenLingo;component/Assets/ScreenLingo.ico", UriKind.Relative)).Stream)
        {
            var ico = new IconBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Assert(ico.Frames.All(f => f.PixelHeight == f.PixelWidth) &&
                ico.Frames.Select(f => f.PixelWidth).Order().SequenceEqual([16,20,24,32,40,48,64,96,128,256]), "Windows icon sizes");
        }
        Assert(w.Commit(new Preferences { Theme="glass" },null,false)==null,"idle glass");
        Save("glass-start",410,648);
        PreviewGlass(w,dir,"glass-idle");
        w.Compact.IsChecked = true;
        w.Shell.Measure(new Size(410,double.PositiveInfinity));
        Save("glass-compact-start",410,(int)Math.Ceiling(w.Shell.DesiredSize.Height));
        Assert(w.CaptionLogo.Visibility == Visibility.Visible && w.BrandRow.Visibility == Visibility.Collapsed, "compact logo");
        PreviewGlass(w,dir,"glass-toolbar");
        Assert(w.Shell.ActualHeight < 145 && w.Scroll.Visibility == Visibility.Collapsed &&
            w.FooterCard.Visibility == Visibility.Collapsed, "no idle panels under glass toolbar");
        w.Compact.IsChecked = false;
        Assert(w.Commit(new Preferences(),null,false)==null,"back to light");
        Save("switch-off",462,570);
        Assert(w.FixArea.IsChecked == false && w.Quick.IsChecked == true &&
            w.GoLabel.Text == "框选并翻译" && w.GoKey.Text == "Ctrl+Alt+T" && w.SelectionHint.Text == "每次翻译都重新框选",
            "new and upgraded profiles start free");
        w.FixArea.IsChecked = true;
        Save("fixed-start",462,540);
        Assert(w.GoLabel.Text == "选择固定区域" && w.GoKey.Text == "Ctrl+Alt+R" &&
            w.SelectionHint.Text.Contains("先框选一次"), "tell first-time users how to pin a region");
        Assert(w.AreaDetails.Visibility == Visibility.Collapsed, "no frame toggle without selection");
        w.SetRegion(new Region(100, 100, 780, 160));
        Assert(w.AreaDetails.Visibility == Visibility.Visible && w.ToggleFrame.Content.Equals("隐藏边框"), "frame enabled on select");
        Assert(w.GoLabel.Text == "翻译固定区域" && w.GoKey.Text == "Ctrl+Alt+T" &&
            w.SelectionHint.Text.Contains("相同位置"), "fixed area ready");
        Save("region-shown",435,528);
        Save("switch-on",462,570);
        Assert(w.Commit(new Preferences { Theme="light", FixedSelection=true }, null, false) == null, "switch light theme");
        Save("switch-light",460,570);
        w.Compact.IsChecked = true;
        Assert(w.Commit(new Preferences { Theme="dark", FixedSelection=true }, null, false) == null, "switch to dark");
        w.Shell.Measure(new Size(374,double.PositiveInfinity));
        Save("compact-fixed",374,(int)Math.Ceiling(w.Shell.DesiredSize.Height));
        Assert(w.Compact.IsChecked == true && w.GoLabel.Text == "翻译固定区域" && w.AreaDetails.ActualHeight > 0 &&
            w.SelectionHint.Visibility == Visibility.Collapsed && w.FooterCard.Visibility == Visibility.Collapsed &&
            w.Scroll.Visibility == Visibility.Collapsed && w.Empty.Visibility == Visibility.Collapsed &&
            w.CompactSlot.Child == w.ReaderButtons && w.Go.ActualWidth > w.GoLabel.ActualWidth + 32, "compact retains fixed controls");
        w.Compact.IsChecked = false;
        Save("fixed-narrow",354,480);
        Assert(w.EmptyIcon.Visibility == Visibility.Collapsed && w.GoLabel.ActualWidth > 0 &&
            w.SelectionHint.ActualHeight > 0, "compact window prioritizes help and controls");
        w.FixArea.IsChecked = false;
        Assert(w.AreaDetails.Visibility == Visibility.Collapsed &&
            w.AreaText.ToolTip == null && engine.Requests == 0, "suspend fixed region");
        w.FixArea.IsChecked = true;
        Assert(w.AreaText.Text.Contains("780 × 160") && w.ToggleFrame.Content.Equals("隐藏边框"), "restore fixed selection");
        w.ToggleFrame.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(w.ToggleFrame.Content.Equals("显示边框") && engine.Requests == 0, "local frame hide");
        Save("region-hidden",435,528);
        w.ToggleFrame.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        s.TranslateAsync([1],DateTime.Now).GetAwaiter().GetResult();
        Assert(w.NotesPane.Visibility == Visibility.Collapsed, "quick view");
        w.Study.IsChecked = true;
        Assert(s.Study && w.NotesPane.Visibility == Visibility.Visible, "study view");
        w.FixArea.IsChecked = false;
        Assert(w.Study.IsChecked == true && s.Notes == Details && engine.Requests == 1 && engine.Explanations == 1,
            "independent selection and reading choices");
        Save("free-study",462,660);
        w.FixArea.IsChecked = true;
        Save("study",416,1100);
        Save("compact",340,540);
        var dark = new Preferences { Theme="dark", TextSize=23, Study=true };
        Assert(w.Commit(dark, null, false) == null && w.Chinese.FontSize == 23 && s.Notes == Details, "keep result on display changes");
        Save("dark",435,1080);
        CheckLearningDisplay(w, engine, s, Save);
        Preferences? saved = null;
        string? typed = null;
        bool forget = false;
        var dialog = new SettingsWindow(dark, (prefs, key, delete) =>
        {
            saved = prefs; typed = key; forget = delete;
            return "模拟保存";
        }, target => target == "ScreenLingo/DeepSeek");
        void Page(string name) => File.WriteAllBytes(Path.Combine(dir,name+".png"), Render((FrameworkElement)dialog.Content,522,695));
        Page("settings");
        dialog.AboutTab.IsChecked = true;
        Page("about-dark");
        dialog.PrivacyInfo.IsExpanded = true;
        Page("privacy-dark");
        dialog.PrivacyInfo.IsExpanded = false;
        Assert(dialog.Icon != null && dialog.AboutLogo.Source != null && dialog.AboutPage.Visibility == Visibility.Visible &&
            dialog.ServicePage.Visibility == Visibility.Collapsed && dialog.Test.Visibility == Visibility.Collapsed &&
            dialog.VersionLabel.Text.StartsWith("v" + typeof(MainWindow).Assembly.GetName().Version!.ToString(3)), "about branding");
        dialog.LearningTab.IsChecked = true;
        Assert(dialog.AboutPage.Visibility == Visibility.Collapsed, "leave about");
        Assert(dialog.Beginner.IsChecked == true && dialog.LearningPage.Visibility == Visibility.Visible
            && dialog.Test.Visibility == Visibility.Collapsed, "beginner default");
        Page("learning-default");
        dialog.HasBasics.IsChecked = true;
        dialog.FoldMasteredGrammar.IsChecked = true;
        dialog.FoldMasteredWords.IsChecked = true;
        Page("mastery-settings");
        dialog.Save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(saved is { FoldMasteredWords: true, FoldMasteredGrammar: true }, "saved mastery options");
        Assert(saved?.HasBasics == true && saved.Provider == "cli" && typed == null && !forget, "learning preference only");
        dialog.ServiceTab.IsChecked = true;
        Assert(dialog.Cli.IsChecked == true && Equals(dialog.Agents.SelectedValue,"codex") && dialog.ApiFields.Visibility == Visibility.Collapsed,
            "default Agent CLI");
        dialog.Agents.SelectedValue="claude";
        Page("agent-claude");
        dialog.Agents.SelectedValue="dsh";
        Page("agent-dsh");
        dialog.SelectAgent("zcode",Path.Combine(AppContext.BaseDirectory,"ScreenLingo.Checks.exe"));
        dialog.Save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(dialog.Status.Text.Contains("测试") && dialog.AgentJson.Text.Contains("zcode"),"block unverified preset");
        dialog.Agents.SelectedValue="custom";
        dialog.Save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(dialog.Status.Text.Contains("适配程序"), "custom CLI requires executable");
        dialog.Agents.SelectedValue="codex";
        dialog.Api.IsChecked = true;
        dialog.AddProfile.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        dialog.BaseAddress.Text="https://api.openai.com/v1";
        dialog.Model.Text="gpt-4.1-mini";
        Assert(dialog.Automatic.IsChecked==true && dialog.EndpointText.Text.EndsWith("/responses"),"auto protocol");
        Page("api");
        dialog.Save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(dialog.Status.Text.Contains("密钥"), "empty API key");
        dialog.Secret.Password = "test-openai";
        dialog.Profiles.SelectedValue="deepseek";
        Assert(dialog.Secret.Password.Length == 0 && dialog.Forget.Visibility == Visibility.Visible
            && !dialog.BaseAddress.IsReadOnly && dialog.Model.Text == "deepseek-flash"
            && dialog.EndpointText.Text.EndsWith("https://api.deepseek.com/responses"), "deepseek preset");
        Page("deepseek");
        dialog.ApiAdvanced.IsExpanded=true;
        Page("api-advanced");
        dialog.ApiAdvanced.IsExpanded=false;
        dialog.BaseAddress.Text="https://api.deepseek.com.example/v1";
        Assert(dialog.KeyHint.Text.Contains("另存") && dialog.Forget.Visibility==Visibility.Collapsed,"fork changed destination");
        dialog.Secret.Password="test-new";
        dialog.Save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(saved?.Active?.IsNamed==true && saved.For("deepseek").BaseUrl=="https://api.deepseek.com"
            && saved.Active.CredentialTarget!="ScreenLingo/DeepSeek","keep original after changing URL");
        dialog.BaseAddress.Text="https://api.deepseek.com";
        dialog.Chat.IsChecked = true;
        dialog.Save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(saved?.HasBasics == true && saved.Active?.Protocol == "chat" && saved.Provider == "deepseek" && typed == null && !forget
            && dialog.EndpointText.Text.EndsWith("https://api.deepseek.com/chat/completions"), "protocol and stored key");
        dialog.Forget.IsChecked = true;
        dialog.Save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(forget && typed == null && saved?.Provider == "deepseek" && !dialog.Test.IsEnabled, "scoped removal");
        dialog.AddProfile.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(!dialog.BaseAddress.IsReadOnly && !dialog.Secret.IsEnabled && dialog.Test.IsEnabled, "custom empty");
        dialog.BaseAddress.Text = "https://example.org/v1/";
        dialog.Model.Text = "vendor/vision";
        dialog.Secret.Password = "test-custom";
        dialog.BaseAddress.Text = "https://example.org/v2";
        Assert(dialog.Secret.Password == "" && dialog.Forget.Visibility == Visibility.Collapsed, "no key carryover");
        Page("custom");
        dialog.Secret.Password = "test-other";
        dialog.Save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(saved?.Active?.Endpoint.AbsoluteUri == "https://example.org/v2/chat/completions" &&
            typed == "test-other" && !forget, "custom save");
        dialog.Cli.IsChecked = true;
        Assert(dialog.Secret.Password.Length == 0, "clear on CLI");
        dialog.KeysTab.IsChecked = true;
        Page("keys");
        dialog.RunKey.Text = dialog.SelectKey.Text;
        dialog.Save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(dialog.Status.Text.Contains("不同"), "duplicate hotkeys");
        dialog.RunKey.Text = "Ctrl+Alt+T";
        dialog.ViewTab.IsChecked = true;
        var choices = dialog.FrameChoices.Children.OfType<RadioButton>().ToArray();
        Assert(choices.Length == 4 && choices[0].IsChecked == true, "default frame and four choices");
        foreach (var choice in choices)
        {
            choice.IsChecked = true;
            dialog.Save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(Equals(saved?.FrameStyle,choice.Tag) && saved?.HasBasics == true && saved?.Provider == "cli",
                "save frame style without resetting user settings");
        }
        dialog.ServiceTab.IsChecked = true;
        dialog.ViewTab.IsChecked = true;
        Page("frame-dark");
        dialog.LightStyle.IsChecked = true;
        choices[0].IsChecked = true;
        Page("theme");
        Assert(dialog.LightStyle.IsChecked == true && dialog.GlassOptions.Visibility == Visibility.Collapsed, "light hides glass controls");
        dialog.GlassStyle.IsChecked = true;
        Assert(dialog.LightStyle.IsChecked == false && dialog.GlassOptions.Visibility == Visibility.Visible, "glass selected");
        byte PreviewAlpha() => ((LinearGradientBrush)dialog.CardPreview.Background).GradientStops[1].Color.A;
        Assert(dialog.Transparency.Value == 72 && dialog.Softness.Value == 80 && PreviewAlpha() is 71,
            "lab soft mist default");
        dialog.Transparency.Value = 75;
        dialog.DarkStyle.IsChecked = true;
        Assert(dialog.GlassStyle.IsChecked == false && dialog.GlassOptions.Visibility == Visibility.Collapsed, "dark hides glass controls");
        dialog.GlassStyle.IsChecked = true;
        dialog.Softness.Value = 0;
        Assert(PreviewAlpha() == 64 && dialog.PreviewBlur.Radius == 0, "unprotected preview");
        dialog.ProtectText.IsChecked = true;
        Assert(PreviewAlpha() >= 178, "readable preview");
        dialog.RestoreMist.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(dialog.PreviewBlur.Radius > 0 && PreviewAlpha() == 71,"reset both sliders and contrast");
        Page("glass-settings");
        dialog.NightMist.IsChecked=true;
        dialog.Transparency.Value=66;
        dialog.Softness.Value=58;
        dialog.ProtectText.IsChecked=true;
        Page("glass-night-settings");
        dialog.DayMist.IsChecked=true;
        Assert(dialog.Transparency.Value==72 && dialog.Softness.Value==80 && dialog.ProtectText.IsChecked==false,"day settings independent");
        dialog.NightMist.IsChecked=true;
        Assert(dialog.Transparency.Value==66 && dialog.Softness.Value==58 && dialog.ProtectText.IsChecked==true && dialog.Resources["FrameNight"] is true,"night settings independent");
        dialog.Save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(saved is { DarkGlass:true, DarkTransparency:66, DarkSoftness:58, DarkContrast:true },"night saved");
        var nightPrefs=saved!;
        dialog.DayMist.IsChecked=true;
        dialog.Save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(saved is { Theme:"glass", MistTransparency: 72, MistSoftness:80, MistContrast:false }, "save glass preferences");
        File.WriteAllBytes(Path.Combine(dir, "frame-small.png"), Render((FrameworkElement)dialog.Content,402,570));
        Assert(SettingsWindow.SampleImage("ja").Length > 300, "sample");
        dialog.Close();
        var nightDialog=new SettingsWindow(nightPrefs,(_,_,_)=>null,_=>false);
        Assert(nightDialog.NightMist.IsChecked==true && nightDialog.Transparency.Value==66 && nightDialog.Softness.Value==58,"reopen night");
        nightDialog.Close();
        var restored = new SettingsWindow(new Preferences { HasBasics = true, Theme = "light", FrameStyle = "bookmark" }, (_,_,_) => null, _ => false);
        Assert(restored.FrameChoices.Children.OfType<RadioButton>().Single(b=>b.IsChecked == true).Tag.Equals("bookmark"), "load style");
        restored.AboutTab.IsChecked = true;
        File.WriteAllBytes(Path.Combine(dir, "about-light.png"), Render((FrameworkElement)restored.Content,522,580));
        File.WriteAllBytes(Path.Combine(dir, "about-small.png"), Render((FrameworkElement)restored.Content,402,427));
        Console.WriteLine("PASS app icon sizes, compact brand and About page");
        restored.LearningTab.IsChecked = true;
        Assert(restored.HasBasics.IsChecked == true && restored.Beginner.IsChecked == false, "level on reopen");
        File.WriteAllBytes(Path.Combine(dir, "learning.png"), Render((FrameworkElement)restored.Content,522,695));
        File.WriteAllBytes(Path.Combine(dir, "learning-small.png"), Render((FrameworkElement)restored.Content,402,427));
        restored.Close();
        CheckSampleButton(dir);
        ReadingBackground? draft=null;
        var reading = new ReadingEditor(new(),"dark",false,value=>{ draft=value; return "模拟保存"; });
        File.WriteAllBytes(Path.Combine(dir,"reading-editor.png"),Render((FrameworkElement)reading.Content,404,357));
        reading.Notes.Text="这是一篇研究睡眠与记忆关系的论文。";
        reading.Save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(draft?.Enabled==true && ModelOutput.BackgroundPrefix(draft).Contains("睡眠与记忆"),"freeform background");
        reading.Notes.Text=new string('a',601);
        reading.Save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(reading.Error.Text.Contains("600") && draft!.Text.Contains("睡眠"),"overlong input preserves draft");
        reading.ClearDraft.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        reading.Save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(reading.Notes.Text=="" && draft==new ReadingBackground(),"clear draft");
        reading.Close();
        CheckParagraphView(dir);
        w.Quick.IsChecked = true;
        Assert(!s.Study && w.NotesPane.Visibility == Visibility.Collapsed, "return quick");
        w.Close();
        app.Shutdown();
    }

    // Opt in only. A local marker window is the capture target. No desktop bytes
    // are written to disk, logged, or passed to a translation provider.
    private static void Desktop()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Exception? error = null;
        var target = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            Topmost = true, ShowInTaskbar = false, Width = 260, Height = 190,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = Brushes.Lime, Content = new Grid() };
        var engine = new FakeEngine();
        var session = new ReadingSession(engine);
        var testStore = new PreferenceStore(Path.Combine(Directory.CreateDirectory("artifacts/checks").FullName, "desktop-test.json"));
        var initial = new Preferences { FixedSelection = true, SelectShortcut = "Ctrl+Alt+Shift+F8", TranslateShortcut = "Ctrl+Alt+Shift+F9" };
        testStore.Save(initial);
        var owner = new MainWindow(session, testStore) { CheckService = _ => null };
        using var timeout = new Timer(_ => Environment.Exit(2), null, 90000, Timeout.Infinite);
        target.Loaded += async (_, _) =>
        {
            try
            {
                Console.WriteLine("Test window loaded");
                await Task.Delay(350);
                var pt = target.PointToScreen(new Point(98,68));
                var region = new Region((int)pt.X,(int)pt.Y,54,42);
                foreach (var brush in new[]{Brushes.Blue,Brushes.Lime,Brushes.Red})
                {
                    if (brush != Brushes.Blue) owner.Show();
                    target.Background = brush;
                    await Task.Delay(200);
                    var bytes = await ScreenCapture.GrabAsync(owner, region, CancellationToken.None);
                    using var stream = new MemoryStream(bytes);
                    var frame = BitmapFrame.Create(stream);
                    Assert(frame.PixelWidth == 54 && frame.PixelHeight == 42 && owner.IsVisible == (brush != Brushes.Blue),"frame dimensions or restore");
                    var img = new FormatConvertedBitmap(frame,PixelFormats.Bgra32,null,0);
                    var pixel = new byte[4];
                    img.CopyPixels(new Int32Rect(27,21,1,1),pixel,4,0);
                    bool match = Math.Abs(pixel[1]-brush.Color.G)<12 && Math.Abs(pixel[2]-brush.Color.R)<12 && Math.Abs(pixel[0]-brush.Color.B)<12;
                    Console.WriteLine($"Expected {brush}: match={match}, target visible={target.IsVisible}");
                    Assert(match,"unexpected pixel after panel hide");
                }
                Console.WriteLine("PASS real capture, two colors, same bounds and owner restored");
                bool checkedOverlay = false;
                _ = owner.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
                {
                    var picker = app.Windows.OfType<RegionPicker>().FirstOrDefault();
                    if (picker == null) return;
                    checkedOverlay = picker.ActualWidth > 200 && picker.ActualHeight > 150;
                    picker.Close();
                });
                Assert(ScreenCapture.Select(owner) == null && checkedOverlay && owner.IsVisible,"overlay dimensions and cancellation");
                Console.WriteLine("PASS selection overlay and cancellation");
                _ = owner.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
                {
                    var picker = app.Windows.OfType<RegionPicker>().First(p => p.InputHitTest(p.PointFromScreen(pt)) != null);
                    var start = picker.PointFromScreen(new Point(pt.X + 54, pt.Y + 42));
                    var end = picker.PointFromScreen(pt);
                    picker.BeginDrag(start);
                    picker.UpdateDrag(end);
                    picker.CompleteDrag(end);
                });
                owner.Go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert(owner.AreaText.Text.Contains("54 × 42") && engine.Requests == 0,
                    $"drag selects but does not translate ({owner.AreaText.Text}, requests={engine.Requests})");
                owner.Go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for(int i = 0; i < 30 && session.Result == null; i++) await Task.Delay(50);
                Assert(owner.Chinese.Text == Sample.Zh && engine.Requests == 1, "click to capture and show result");
                owner.Study.IsChecked = true;
                Assert(owner.NotesPane.IsVisible && engine.Requests == 1 && engine.Explanations == 1, "reuse previous frame");
                Console.WriteLine("PASS reverse drag, click to capture and display, switch to study with mock engine");
                await VerifyDesktopAsync(owner, target, initial, testStore, engine);
            }
            catch(Exception ex) { error = ex; }
            finally { app.Shutdown(); }
        };
        app.Run(target);
        if(error != null) throw error;
    }
}
