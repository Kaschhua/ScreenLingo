using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ScreenLingo.Desktop;
using ScreenLingo.Engine;
using ScreenLingo.Views;

namespace ScreenLingo.Checks;

internal static partial class Program
{
    private static async Task CheckServicePrompt()
    {
        var api = new Preferences { Provider = "deepseek" };
        Assert(api.ServiceProblem(_ => false)?.Contains("密钥") == true, "missing API key");
        Assert(api.ServiceProblem(target => target == api.Active!.CredentialTarget) == null, "selected API key");
        var missing = new Preferences { Agent = new("custom", Path.Combine(Path.GetTempPath(), Guid.NewGuid()+".exe")) };
        Assert(missing.ServiceProblem(_ => true) != null, "missing CLI");
        var cli = new AgentCli("zcode") { OverridePath = Environment.ProcessPath! };
        var stale = new Preferences { Agent = cli };
        Assert(stale.ServiceProblem(_ => false)?.Contains("测试连接") == true, "unverified experimental CLI");
        Assert((stale with { Agent = cli with { Verified = cli.Stamp() } }).ServiceProblem(_ => false) == null, "verified CLI");
        var engine = new FakeEngine();
        var session = new ReadingSession(engine);
        int prompts = 0;
        session.SetupNeeded += _ => { Assert(session.Stage == Work.Idle, "prompt after request"); prompts++; };
        foreach (int status in new[] { 408, 429, 500, 503, 401, 403, 404 })
        {
            engine.Translate = () => Task.FromException<Translation>(new TranslationException("API") { HttpStatus = status });
            await session.TranslateAsync([1],DateTime.Now);
            Assert(prompts == (status switch { 401 => 1, 403 => 2, 404 => 3, _ => 0 }), "prompt policy " + status);
        }
        engine.Translate = () => Task.FromResult(Sample);
        engine.Explain = () => Task.FromException<Lesson>(new TranslationException("login") { Kind = FailureKind.Setup });
        await session.SwitchAsync(true);
        await session.TranslateAsync([1], DateTime.Now);
        Assert(prompts == 4 && engine.Explanations == 1 && session.Result == Sample, "failed login keeps translation");
        var slow = new TaskCompletionSource<Translation>();
        engine.Translate = () => slow.Task;
        var pending = session.TranslateAsync([2], DateTime.Now);
        session.Cancel();
        slow.SetException(new TranslationException("expired") { HttpStatus = 401 });
        await pending;
        Assert(prompts == 4, "cancelled request cannot open settings");
        Console.WriteLine("PASS local service checks, login failures, network errors and stale results");
    }

    private static void CheckPromptWindow()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var timeout = new System.Threading.Timer(_ => Environment.Exit(2), null, 20000, -1);
        var engine = new FakeEngine();
        int checks = 0;
        var owner = new MainWindow(new ReadingSession(engine)) {
            CheckService = _ => { checks++; return "未配置翻译服务"; }, ShowInTaskbar = false, ShowActivated = false
        };
        owner.Show();
        Assert(checks == 0 && owner.OwnedWindows.Count == 0, "quiet launch");
        foreach (bool configure in new[] { false, true })
        {
            bool visited = false;
            var action = owner.Dispatcher.InvokeAsync(() =>
            {
                var prompt = owner.OwnedWindows.OfType<ServicePrompt>().Single();
                if (!configure) { prompt.Close(); return; }
                owner.Dispatcher.InvokeAsync(() =>
                {
                    var settings = owner.OwnedWindows.OfType<SettingsWindow>().Single();
                    visited = settings.ServiceTab.IsChecked == true;
                    settings.Close();
                },DispatcherPriority.ApplicationIdle);
                prompt.Configure.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            },DispatcherPriority.ApplicationIdle);
            owner.Go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            action.Task.GetAwaiter().GetResult();
            Assert(visited == configure && owner.OwnedWindows.Count == 0 && engine.Requests == 0, "cancel or open service settings");
        }
        Assert(checks == 2, "one local check per attempt");
        owner.Close();
        app.Shutdown();
        Console.WriteLine("PASS quiet launch, dismiss, open settings, no auto-submit");
    }
}
