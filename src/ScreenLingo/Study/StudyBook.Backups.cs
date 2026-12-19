using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace ScreenLingo.Study;

internal sealed partial class StudyBook
{
    internal string BackupRoot => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, "Backups");
    private string DisabledFile => Path.Combine(BackupRoot, "daily-disabled");
    internal bool Automatic => !File.Exists(DisabledFile);
    internal string? BackupWarning { get; private set; }

    internal void SetAutomatic(bool enabled)
    {
        if (enabled) File.Delete(DisabledFile);
        else AtomicWrite(DisabledFile, _ => { });
        BackupWarning = null;
    }

    internal static void AtomicWrite(string file, Action<Stream> output)
    {
        string dest = Path.GetFullPath(file);
        string dir = Path.GetDirectoryName(dest)!;
        Directory.CreateDirectory(dir);
        string temp = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output(stream);
                stream.Flush(true);
            }
            File.Move(temp, dest, overwrite:true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static void SaveJson(string file, BookArchive data) =>
        AtomicWrite(file, stream => stream.Write(data.Encode()));

    private string Recovery(BookArchive data, string reason)
    {
        string file = Path.Combine(BackupRoot, "Recovery", $"{reason}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json");
        try { SaveJson(file, data); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException("无法创建恢复点，已停止写入。请检查备份目录权限和磁盘空间。", ex);
        }
        return file;
    }

    private static bool DailyName(string name) =>
        DateTime.TryParseExact(name,"yyyy-MM-dd'.json'",CultureInfo.InvariantCulture,DateTimeStyles.None,out _);

    private static FileInfo[] ListFiles(string dir) => Directory.Exists(dir)
        ? new DirectoryInfo(dir).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).ToArray() : [];

    internal FileInfo[] Backups() => ListFiles(Path.Combine(BackupRoot,"Daily"))
        .Concat(ListFiles(Path.Combine(BackupRoot,"Recovery"))).OrderByDescending(f => f.LastWriteTimeUtc).ToArray();

    private readonly object _dailyGate = new();
    private void DailyBackup()
    {
        lock (_dailyGate)
        {
            try
            {
                if (!Automatic) return;
                string dir = Path.Combine(BackupRoot,"Daily");
                string file = Path.Combine(dir, DateTime.Now.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture) + ".json");
                if (File.Exists(file)) return;
                SaveJson(file,Snapshot());
                foreach (var stale in ListFiles(dir).Where(f => DailyName(f.Name))
                    .OrderByDescending(f => f.Name,StringComparer.Ordinal).Skip(7))
                    stale.Delete();
                BackupWarning = null;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
                SqliteException or InvalidOperationException or InvalidCastException)
            {
                // Daily export is best effort; never report an already committed edit as failed.
                BackupWarning = "学习记录已保存，但自动备份未完成。请检查磁盘空间和目录权限。";
            }
        }
    }
}
