using System;
using System.Linq;
using System.Runtime.InteropServices;

namespace ScreenLingo.Engine;

internal static class ApiCredential
{
    private const uint Generic = 1;
    private const uint LocalMachine = 2; // Same user, same machine, across logon sessions.
    private const int NotFound = 1168;
    private const int MaxBytes = 5 * 512;

    internal static bool IsValidKey(string key) =>
        key is { Length: > 0 and <= MaxBytes / 2 } && key.All(c => c is >= '!' and <= '~');

    // Short local gateway tokens can also be ordinary words. Only match them as entire fields.
    internal static bool ContainsKey(string? value, string key) =>
        !string.IsNullOrEmpty(value) && !string.IsNullOrEmpty(key) &&
        (value == key || (key.Length >= 8 && value.Contains(key, StringComparison.Ordinal)));

    public static bool Exists(string target)
    {
        if (!CredReadW(target, Generic, 0, out var buffer))
        {
            if (Marshal.GetLastPInvokeError() == NotFound) return false;
            throw new TranslationException("无法查询 Windows 凭据，请检查当前用户权限。");
        }
        CredFree(buffer);
        return true;
    }

    public static string? Read(string target)
    {
        if (!CredReadW(target, Generic, 0, out var buffer))
        {
            if (Marshal.GetLastPInvokeError() == NotFound) return null;
            throw new TranslationException("无法读取 Windows 凭据管理器中的 API 密钥。");
        }
        try
        {
            var entry = Marshal.PtrToStructure<Credential>(buffer);
            if (entry.Blob != 0 && entry.BlobSize is > 0 and <= MaxBytes && entry.BlobSize % 2 == 0)
            {
                string key = Marshal.PtrToStringUni(entry.Blob, (int)entry.BlobSize / 2)!;
                if (IsValidKey(key)) return key;
            }
            throw new TranslationException("保存的 API 密钥格式无效，请重新输入。");
        }
        finally { CredFree(buffer); }
    }

    public static void Save(string key, string target)
    {
        if (!IsValidKey(key)) throw new TranslationException("请检查 API 密钥的长度和字符，不能包含空格或换行。");
        var entry = new Credential
        {
            Type = Generic,
            TargetName = target,
            UserName = "ScreenLingo",
            Persist = LocalMachine,
            BlobSize = (uint)key.Length * 2,
            Blob = Marshal.StringToCoTaskMemUni(key)
        };
        try
        {
            if (!CredWriteW(ref entry, 0))
                throw new TranslationException("无法将 API 密钥保存到 Windows 凭据管理器。");
        }
        finally { Marshal.ZeroFreeCoTaskMemUnicode(entry.Blob); }
    }

    public static void Delete(string target)
    {
        if (!CredDeleteW(target, Generic, 0) && Marshal.GetLastPInvokeError() != NotFound)
            throw new TranslationException("无法从 Windows 凭据管理器删除 API 密钥。");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags, Type;
        public string? TargetName, Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint BlobSize;
        public nint Blob;
        public uint Persist, AttributeCount;
        public nint Attributes;
        public string? TargetAlias, UserName;
    }

    [DllImport("advapi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredReadW(string target, uint type, uint flags, out nint buffer);
    [DllImport("advapi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWriteW(ref Credential credential, uint flags);
    [DllImport("advapi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDeleteW(string target, uint type, uint flags);
    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern void CredFree(nint buffer);
}
