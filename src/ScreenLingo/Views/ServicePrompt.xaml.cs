using System.Windows;
using ScreenLingo.Desktop;

namespace ScreenLingo.Views;

internal partial class ServicePrompt : Window
{
    internal ServicePrompt(string reason, string theme, bool darkGlass)
    {
        InitializeComponent();
        Reason.Text = reason;
        Palette.Apply(this, theme, darkGlass);
        SourceInitialized += (_, _) => Palette.Apply(this, theme, darkGlass);
        Loaded += (_, _) => WindowPlacement.EnsureVisible(this);
    }

    private void ConfigureService(object sender, RoutedEventArgs e) => DialogResult = true;
}
