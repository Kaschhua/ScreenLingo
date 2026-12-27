using System;
using System.Windows;

namespace ScreenLingo;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is ["--check-package"])
        {
            // WPF generates a void Main that ignores the value returned by Application.Run().
            Environment.ExitCode = PackageCheck.Run();
            Shutdown(Environment.ExitCode);
            return;
        }
        // A previous CLI request may have been interrupted even if the current provider is API.
        Engine.CodexWorkspace.Recover();
        StartupUri = new Uri("MainWindow.xaml", UriKind.Relative);
    }
}
