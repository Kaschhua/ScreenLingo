using System;
using System.Windows;
namespace GlassLab;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        var app = new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
        if (args.Length == 2 && args[0] == "--check") return GlassCheck.Run(app, args[1]);
        return app.Run(new LabWindow());
    }
}
