using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Data.Sqlite;
using ScreenLingo.Study;

namespace ScreenLingo.Views;

public partial class LessonView
{
    internal static event Action<Bookmark>? Saved;
    internal static event Action? BookChanged;
    internal static void RefreshStars() => BookChanged?.Invoke();
    private readonly List<(Bookmark Item, Button Button)> _buttons = [];
    private int _generation;
    internal StudyBook Book { get; set; } = StudyBook.Local;

    private Button CreateBookmarkButton(Bookmark item)
    {
        var button = new Button {
            Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(6, 4, 0, 0),
            MinWidth = 32, VerticalAlignment = VerticalAlignment.Top
        };
        button.SetResourceReference(StyleProperty, "Flat");
        button.Click += async (_, _) => await SaveBookmark(button, item);
        _buttons.Add((item, button));
        SetState(button, item, BookmarkState.New);
        return button;
    }

    private static void SetState(Button button, Bookmark item, BookmarkState state)
    {
        string type = item.Word == null ? "语法" : "单词";
        var (label, hint) = state switch {
            BookmarkState.Saved => ("★", "已收藏本句"),
            BookmarkState.OtherExample => ("★ 追加例句", "已有此条目，点击保存本句与讲解"),
            _ => ("☆", "收藏到学习本，保存本句、译文和讲解到本机")
        };
        button.Content = label;
        button.SetResourceReference(ForegroundProperty, state == BookmarkState.Saved ? "Star" : "Accent");
        button.FontSize = label.Length == 1 ? 21 : 13;
        button.ToolTip = hint;
        ToolTipService.SetShowOnDisabled(button, true);
        AutomationProperties.SetName(button, $"{type} {item.Name}，{hint}");
        button.IsEnabled = state != BookmarkState.Saved;
    }

    private void RefreshRelated(Bookmark item)
    {
        if (_buttons.Any(x => x.Item.Table == item.Table && x.Item.Key == item.Key))
            RefreshBookmarks();
    }

    internal static bool StorageError(Exception e) =>
        e is IOException or SqliteException or UnauthorizedAccessException or InvalidDataException
            or InvalidOperationException or TypeInitializationException or DllNotFoundException;

    private static void Retry(Button button, Exception error)
    {
        button.Content = "重试收藏";
        button.FontSize = 13;
        button.ToolTip = error is InvalidDataException ? error.Message : "学习本读写失败，请检查磁盘空间和目录权限后重试";
        AutomationProperties.SetName(button, "学习本读写失败，重试收藏");
        button.IsEnabled = true;
    }

    private void RefreshBookmarks()
    {
        if (IsLoaded) _ = ReadBookmarksAsync();
        else ++_generation;
    }

    private void ApplyMastery(bool[] flags)
    {
        bool changed = !_mastered.SequenceEqual(flags) && (_mastered.Contains(true) || flags.Contains(true));
        _mastered = flags;
        if (changed && (_foldGrammar || _foldWords) && _translation != null)
            RenderRows(_translation, _lesson);
    }

    internal async Task ReadBookmarksAsync()
    {
        int generation = ++_generation;
        if (_buttons.Count == 0) return;
        var items = _buttons.Select(x => x.Item).ToArray();
        var book = Book;
        try
        {
            var (states, mastered) = await Task.Run(() => book.LookupWithMastery(items));
            if (generation != _generation) return;
            ApplyMastery(mastered);
            for (int i = 0; i < states.Length; i++)
                SetState(_buttons[i].Button, items[i], states[i]);
        }
        catch (Exception ex) when (StorageError(ex) || ex is InvalidCastException)
        {
            if (generation != _generation) return;
            ApplyMastery([]);
            foreach (var row in _buttons) Retry(row.Button, ex);
        }
    }

    private async Task SaveBookmark(Button button, Bookmark item)
    {
        if (!Book.Exists && MessageBox.Show(Window.GetWindow(this),
            "收藏会将本句原文、译文和所选讲解保存在本机学习本中，不保存截图。可在学习本中移除。继续吗？",
            "收藏到学习本", MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return;
        button.IsEnabled = false;
        button.Content = "…";
        try
        {
            var owner = Window.GetWindow(this) as MainWindow;
            var book = Book;
            var undo = await Task.Run(() => book.SaveWithUndo(item));
            SetState(button, item, BookmarkState.Saved);
            Motion.Pop(button);
            owner?.BookmarkSaved(item, undo);
            Saved?.Invoke(item);
        }
        catch (Exception ex) when (StorageError(ex)) { Retry(button, ex); }
    }
}
