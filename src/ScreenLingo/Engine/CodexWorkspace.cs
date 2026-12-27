using System;
using System.IO;
using System.Security;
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
    private static readonly string[] RequestFiles = ["input.png", "result.json", "schema.json", "instructions.txt"];
    public string Folder { get; }

    public CodexWorkspace() : this(Root) { }

    internal CodexWorkspace(string root)
    {
        Directory.CreateDirectory(root);
        if (IsLink(root)) throw new IOException("请求目录不可用。");
        Folder = Path.Combine(root, Guid.NewGuid().ToString("N"));
        using var user = WindowsIdentity.GetCurrent();
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new FileSystemAccessRule(user.User!, FileSystemRights.FullControl,
            InheritanceFlags.ObjectInherit | InheritanceFlags.ContainerInherit, PropagationFlags.None,
            AccessControlType.Allow));
        new DirectoryInfo(Folder).Create(security);
        lease = File.Open(Path.Combine(Folder, "lease"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
    }

    private static bool IsLink(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    public static void Recover() => Recover(Root);

    internal static void Recover(string root)
    {
        try
        {
            if (!Directory.Exists(root) || IsLink(root)) return;
            foreach (var dir in Directory.EnumerateDirectories(root))
                if (Guid.TryParseExact(Path.GetFileName(dir), "N", out _))
                    Clean(dir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { }
    }

    private static void Clean(string dir)
    {
        try
        {
            if (IsLink(dir)) return;
            string path = Path.Combine(dir, "lease");
            if (!File.Exists(path) || IsLink(path)) return;
            bool complete = true;
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                // A locked attachment must not prevent other private files from being removed.
                foreach (string file in RequestFiles)
                {
                    try { File.Delete(Path.Combine(dir, file)); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { complete = false; }
                }
            }
            if (!complete) return; // Keep the lease marker so the next launch can retry.
            File.Delete(path);
            Directory.Delete(dir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { }
    }

    public void Dispose()
    {
        lease.Dispose();
        Clean(Folder);
    }
}
