using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using ScreenLingo.Study;

namespace ScreenLingo.Views;

public partial class TransferView : UserControl
{
    private StudyBook _book = StudyBook.Local;
    private BookFilter _filter = new();
    private bool _grammar;
    private BookArchive? _local, _incoming;
    private ImportPlan? _plan;
    internal event Action? Exit;
    internal bool Busy { get; private set; }
    internal bool Imported { get; private set; }

    public TransferView() => InitializeComponent();

    internal void Open(StudyBook book, bool grammar, BookFilter filter)
    {
        _book = book;
        _filter = filter;
        _grammar = grammar;
        Imported = false;
        Visibility = Visibility.Visible;
        All.IsChecked = true;
        ScopeHint.Text = $"筛选结果采用当前{(grammar ? "语法" : "单词")}页的条件，包含所有分页。";
        Status.Text = "";
        Page(Home);
        _ = Run("正在读取学习本…", async () =>
        {
            await Refresh();
            return _book.BackupWarning ?? "";
        });
    }

    internal void Hide()
    {
        Visibility = Visibility.Collapsed;
        Files.Children.Clear();
        _plan = null;
        _incoming = _local = null;
    }

    private void Page(StackPanel target)
    {
        foreach (var part in new[] { Home, Files, Preview })
            part.Visibility = part == target ? Visibility.Visible : Visibility.Collapsed;
        Title.Text = target == Home ? "数据管理" : target == Files ? "本机恢复点" : "导入预览";
        Return.Content = target == Home ? "← 学习本" : "← 返回";
        Scroll.ScrollToTop();
        Return.Focus();
    }

    internal void Back()
    {
        if (Busy) return;
        if (Home.Visibility == Visibility.Visible) Exit?.Invoke();
        else
        {
            _plan = null;
            _incoming = null;
            Status.Text = "";
            Page(Home);
        }
    }

    private void GoBack(object sender, RoutedEventArgs e) => Back();

    private async Task Run(string progress, Func<Task<string>> action)
    {
        if (Busy) return;
        Busy = true;
        IsEnabled = false;
        Status.Text = progress;
        try { Status.Text = await action(); }
        catch (Exception ex) when (LessonView.StorageError(ex) || ex is InvalidCastException or
            System.ComponentModel.Win32Exception or ArgumentException or NotSupportedException)
        {
            Status.Text = ex is InvalidDataException ? ex.Message : "操作未完成，请检查文件、目录权限和磁盘空间。";
        }
        finally { IsEnabled = true; Busy = false; }
    }

    private async Task Refresh()
    {
        _local = await Task.Run(() => _book.Snapshot());
        Totals.Text = _local.Summary;
        Automatic.IsChecked = _book.Automatic;
        var files = _book.Backups();
        History.IsEnabled = files.Length > 0;
        Last.Text = files.Length > 0 ? $"最近备份   {files[0].LastWriteTime:yyyy-MM-dd HH:mm:ss}" : "暂无本机备份";
    }

    private async void ToggleDaily(object sender, RoutedEventArgs e)
    {
        bool enabled = Automatic.IsChecked == true;
        await Run("正在保存…", async () =>
        {
            await Task.Run(() => _book.SetAutomatic(enabled));
            return enabled ? "已启用每日备份。" : "已关闭每日备份，现有备份保留。";
        });
        Automatic.IsChecked = _book.Automatic;
    }

    private async void ShowFolder(object sender, RoutedEventArgs e) =>
        await Run("", () =>
        {
            Directory.CreateDirectory(_book.BackupRoot);
            Process.Start(new ProcessStartInfo(_book.BackupRoot) { UseShellExecute = true });
            return Task.FromResult("");
        });

    private async void ShowHistory(object sender, RoutedEventArgs e) =>
        await Run("正在读取恢复点…", async () =>
        {
            var files = await Task.Run(() => _book.Backups());
            Files.Children.Clear();
            foreach (var file in files)
            {
                string kind = file.Name.StartsWith("BeforeRestore-") ? "替换前" :
                    file.Name.StartsWith("BeforeImport-") ? "合并前" :
                    file.Name.StartsWith("BeforeUpgrade-") ? "升级前" : "每日备份";
                var button = new Button { Style = (Style)FindResource("Cell"), ToolTip = file.Name,
                    Content = $"{file.LastWriteTime:yyyy-MM-dd  HH:mm:ss}     {kind}    ›" };
                button.Click += async (_, _) => await PreviewFile(file.FullName);
                Files.Children.Add(button);
            }
            Page(Files);
            return "点击任意备份查看导入预览。";
        });

    private async void ExportJson(object sender, RoutedEventArgs e) => await Export("Backup");
    private async void ExportOther(object sender, RoutedEventArgs e) => await Export((string)((Button)sender).Tag);

    private async Task Export(string kind)
    {
        bool json = kind == "Backup", csv = kind is "summary" or "details";
        string ext = json ? ".json" : csv ? ".csv" : ".tsv";
        var dialog = new SaveFileDialog { Filter = $"{ext.ToUpperInvariant()} 文件|*{ext}", DefaultExt = ext,
            FileName = $"ScreenLingo-{kind}-{DateTime.Now:yyyyMMdd-HHmmss}{ext}" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        string path = dialog.FileName;
        if (json && Path.GetFileName(path).StartsWith("preferences",StringComparison.OrdinalIgnoreCase)
            && string.Equals(Path.GetDirectoryName(path),Path.GetDirectoryName(_book.BackupRoot),StringComparison.OrdinalIgnoreCase))
        {
            Status.Text = "请另选文件，避免覆盖译读设置。";
            return;
        }
        if (!Path.GetExtension(path).Equals(ext,StringComparison.OrdinalIgnoreCase))
        {
            Status.Text = $"请选择 {ext} 文件。";
            return;
        }
        bool? grammar = json || All.IsChecked == true ? null : Filtered.IsChecked == true ? _grammar : Points.IsChecked == true;
        var filter = Filtered.IsChecked == true && !json ? _filter : null;
        await Run("正在导出…", () => Task.Run(() =>
        {
            var data = _book.Snapshot(grammar, filter);
            if (json) StudyBook.SaveJson(path,data);
            else if (data.Items.Count == 0) return "所选范围没有可导出的内容。";
            else if (csv) StudyExport.Csv(path,data,kind == "details");
            else StudyExport.Anki(path,data,kind == "blank");
            return $"已导出 {data.Items.Count} 个条目到 {Path.GetFileName(path)}";
        }));
    }

    private async void PickFile(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Filter = "译读备份|*.json" };
        if (picker.ShowDialog(Window.GetWindow(this)) == true) await PreviewFile(picker.FileName);
    }

    internal async Task PreviewFile(string path) => await Run("正在校验备份…", async () =>
    {
        _incoming = await Task.Run(() => BookArchive.Load(path));
        await Refresh();
        Merge.IsChecked = true;
        Prefer.IsChecked = false;
        FileTitle.Text = $"{Path.GetFileName(path)}\n{_incoming.SavedAt.LocalDateTime:yyyy-MM-dd HH:mm:ss}";
        Incoming.Text = _incoming.Summary;
        Page(Preview);
        return await Plan();
    });

    private async void Recalculate(object sender, RoutedEventArgs e) => await Run("正在计算…",Plan);

    private async Task<string> Plan()
    {
        _plan = null;
        Confirm.IsEnabled = false;
        bool replace = Replace.IsChecked == true, prefer = Prefer.IsChecked == true;
        Prefer.Visibility = replace ? Visibility.Collapsed : Visibility.Visible;
        Impact.Text = replace ? "完整替换将清除本机现有学习记录，仅保留此备份中的内容。" :
            "重复条目追加新语境，保留较早的收藏时间。不同笔记与讲解会标记来源并合并，同句译文优先保留本机版本。";
        Report.Text = "";
        _plan = await Task.Run(() => ImportPlan.Create(_local!,_incoming!,replace,prefer));
        Report.Text = (replace ? $"将替换本机 {_local!.Items.Count} 个条目\n" :
            $"新增单词 {_plan.AddedWords}   ·   新增语法 {_plan.AddedGrammar}\n新增语境 {_plan.AddedExamples}   ·   重复条目 {_plan.Duplicates}\n存在差异的条目 {_plan.Conflicts}\n") +
            "导入后\n" + _plan.After.Summary;
        Confirm.Content = replace ? "确认完整替换" : "确认合并";
        Confirm.IsEnabled = true;
        return "";
    }

    private async void ConfirmImport(object sender, RoutedEventArgs e)
    {
        if (_plan == null) return;
        if (_plan.Replace && MessageBox.Show(Window.GetWindow(this),
            $"当前 {_plan.Before.Items.Count} 个条目将被备份中的 {_plan.After.Items.Count} 个条目替换，是否继续？",
            "完整替换学习本", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await ApplyPlan();
    }

    internal async Task ApplyPlan() => await Run("正在创建恢复点并导入…", async () =>
    {
        var plan = _plan ?? throw new InvalidDataException("请重新预览备份。");
        await Task.Run(() => _book.Import(plan));
        _plan = null;
        _incoming = null;
        Imported = true;
        LessonView.RefreshStars();
        Page(Home);
        await Refresh();
        return "已导入。可从「查看与恢复」找回导入前的数据。";
    });
}
