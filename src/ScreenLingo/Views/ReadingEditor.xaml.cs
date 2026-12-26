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
        Loaded += (_,_) => { WindowPlacement.EnsureVisible(this); BookTitle.Focus(); };
        Notes.TextChanged += (_,_) => UpdateHint();
        BookTitle.Text=data.Title;
        Notes.Text=data.Notes;
        UseBackground.IsChecked=data.Enabled || data.Title.Length==0;
        UpdateHint();
    }

    private void UpdateHint()
    {
        Count.Text=$"{Notes.Text.Length} / 500";
        Hint.Visibility=Notes.Text.Length==0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ResetDraft(object sender,RoutedEventArgs e)
    {
        BookTitle.Clear();
        Notes.Clear();
        UseBackground.IsChecked=true;
        Error.Visibility=Visibility.Collapsed;
        BookTitle.Focus();
    }

    private void SaveDraft(object sender,RoutedEventArgs e)
    {
        var data=new ReadingBackground(BookTitle.Text,Notes.Text,UseBackground.IsChecked==true).Normalize();
        var problem=data.Title.Length==0 && data.Notes.Length>0 ? "请填写作品名称，或清空说明。" : _save(data);
        if (problem==null) { DialogResult=true; return; }
        Error.Text=problem;
        Error.Visibility=Visibility.Visible;
    }
}
