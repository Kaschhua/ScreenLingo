using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace ScreenLingo;

internal static class LanguageCode
{
    // A language is independent of the script/region used to write it.
    private static readonly Regex Tag = new(@"^([a-z]{2,3})(?:[-_][a-z]{4})?(?:[-_](?:[a-z]{2}|[0-9]{3}))?\z",
        RegexOptions.CultureInvariant);
    private static readonly Lazy<Dictionary<string,string>> Aliases = new(() =>
    {
        var result = new Dictionary<string,string>(StringComparer.Ordinal);
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.NeutralCultures))
        {
            var iso = culture.TwoLetterISOLanguageName;
            if (iso.Length == 2 && iso != "iv" && culture.ThreeLetterISOLanguageName is { Length:3 } three)
                result.TryAdd(three,iso);
        }
        return result;
    });

    internal static string Parse(string? value)
    {
        var tag = value?.Trim().ToLowerInvariant() ?? "";
        if (tag is "mixed" or "mul") return "mixed";
        var match = Tag.Match(tag);
        if (!match.Success) return "other";
        string code = match.Groups[1].Value;
        if (!IsStored(code)) return "other";
        return code.Length==3 && Aliases.Value.TryGetValue(code,out var common) ? common : code;
    }

    // Backup compatibility must not depend on which locales the importing PC has.
    internal static bool IsStored(string? code) => code is "mixed" or "other" ||
        (code is {Length: 2 or 3} and not ("und" or "zxx" or "mul" or "iv") && code.All(char.IsAsciiLetterLower));

    internal static string Label(string code)
    {
        if (code=="") return "全部语言";
        if (code=="mixed") return "混合";
        if (code=="other" || !IsStored(code)) return "其他语言";
        // Ask Windows ICU for a Chinese name even if the desktop language is English.
        try
        {
            var name = new char[128];
            int status = 0;
            int length = DisplayLanguage(code, "zh_CN", name, name.Length, ref status);
            if (status<=0 && length>0 && length<name.Length && name[0]>127)
                return new string(name,0,length);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
        try
        {
            var culture = CultureInfo.GetCultureInfo(code);
            if (culture.DisplayName.Any(c=>c is >= '一' and <= '龥')) return culture.DisplayName;
        }
        catch (CultureNotFoundException) { }
        return code.ToUpperInvariant();
    }

    [DllImport("icu.dll", EntryPoint="uloc_getDisplayLanguage", ExactSpelling=true, CallingConvention=CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DisplayLanguage(string locale, string displayLocale,
        [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType=UnmanagedType.U2)] char[] output, int capacity, ref int status);
}
