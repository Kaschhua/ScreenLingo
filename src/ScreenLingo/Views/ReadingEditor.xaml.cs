using System;
using System.Windows;
using ScreenLingo.Desktop;
using ScreenLingo.Engine;

namespace ScreenLingo.Views;

internal partial class ReadingEditor : Window
{
    private readonly Func<ReadingBackground,string?> _save;

    internal ReadingEditor(ReadingBackground data, string theme, bool darkGlass, Func<ReadingBackground,string?> save)
    {
        _save=save;
        InitializeComponent();
        Palette.Apply(this,theme,darkGlass);
        SourceInitialized += (_,_) => Palette.Apply(this,theme,darkGlass);
        Loaded += (_,_) => { WindowPlacement.EnsureVisible(this); Notes.Focus(); };
        Notes.TextChanged += (_,_) => UpdateHint();
        Notes.Text=data.Text;
        UseBackground.IsChecked=data.Enabled || data.Text.Length==0;
        UpdateHint();
    }

    private void UpdateHint()
    {
        Count.Text=$"{Notes.Text.ReplaceLineEndings("\n").Length} / {ReadingBackground.Limit}";
        Hint.Visibility=Notes.Text.Length==0 ? Visibility.Visible : Visibility.Collapsed;
        Error.Visibility=Visibility.Collapsed;
    }

    private void ResetDraft(object sender,RoutedEventArgs e)
    {
        Notes.Clear();
        UseBackground.IsChecked=true;
        Error.Visibility=Visibility.Collapsed;
        Notes.Focus();
    }

    private void SaveDraft(object sender,RoutedEventArgs e)
    {
        string text = Notes.Text.ReplaceLineEndings("\n").Trim();
        var problem = text.Length>ReadingBackground.Limit ? $"请将阅读背景缩短到 {ReadingBackground.Limit} 个字符以内。" :
            _save(new ReadingBackground(text,UseBackground.IsChecked==true).Normalize());
        if (problem==null) { DialogResult=true; return; }
        Error.Text=problem;
        Error.Visibility=Visibility.Visible;
    }
}
