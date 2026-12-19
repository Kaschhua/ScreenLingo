using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace ScreenLingo.Engine;

// Only known files in our own GUID directories are removed. A live request keeps its
// lease open exclusively so startup recovery also works across multiple UI processes.
internal sealed class CodexWorkspace : IDisposable
{
    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenLingo", "Requests");
    private readonly FileStream lease;
    public string Folder { get; } = Path.Combine(Root, Guid.NewGuid().ToString("N"));

    public CodexWorkspace()
    {
        Directory.CreateDirectory(Root);
        using var user = WindowsIdentity.GetCurrent();
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new FileSystemAccessRule(user.User!, FileSystemRights.FullControl,
            InheritanceFlags.ObjectInherit | InheritanceFlags.ContainerInherit, PropagationFlags.None,
            AccessControlType.Allow));
        new DirectoryInfo(Folder).Create(security);
        lease = File.Open(Path.Combine(Folder, "lease"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
    }

    public static void Recover()
    {
        try
        {
            if (!Directory.Exists(Root)) return;
            foreach (var dir in Directory.EnumerateDirectories(Root))
                if (Guid.TryParseExact(Path.GetFileName(dir), "N", out _))
                    Clean(dir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static void Clean(string dir)
    {
        try
        {
            if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) return;
            string path = Path.Combine(dir, "lease");
            using (File.Open(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
            {
                File.Delete(Path.Combine(dir, "input.png"));
                File.Delete(Path.Combine(dir, "result.json"));
                File.Delete(Path.Combine(dir, "schema.json"));
                File.Delete(Path.Combine(dir, "instructions.txt"));
            }
            File.Delete(path);
            Directory.Delete(dir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        lease.Dispose();
        Clean(Folder);
    }
}
