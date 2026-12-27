using System;
using System.IO;

namespace ScreenLingo.Engine;

// Only structured metadata crosses this boundary. Never log prompts, provider messages or credentials.
internal sealed record LessonFailure(FailureKind Kind, int? HttpStatus, int[] Sentences, int Retry, long ElapsedMs)
{
    internal static void Record(LessonFailure failure) => Record(failure,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenLingo"));

    internal static void Record(LessonFailure failure, string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "lesson-errors.log");
            if (File.Exists(path) && new FileInfo(path).Length >= 128 * 1024)
                File.Move(path, path + ".1", true);
            File.AppendAllText(path, $"{DateTimeOffset.Now:O} {failure.Kind} http={failure.HttpStatus?.ToString() ?? "-"} " +
                $"sentences={string.Join(",", failure.Sentences)} retry={failure.Retry} ms={failure.ElapsedMs}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // A busy or read-only log must not interrupt lesson recovery.
        }
    }
}
