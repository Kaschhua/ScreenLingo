using System;
using System.IO;
using System.Linq;
using ScreenLingo.Engine;

namespace ScreenLingo.Checks;

internal static partial class Program
{
    private static void CheckPrivacy()
    {
        var scratch = Directory.CreateTempSubdirectory("ScreenLingo-Privacy-");
        var root = scratch.FullName;
        try
        {
            var work = new CodexWorkspace(root);
            string image = Path.Combine(work.Folder, "input.png");
            string result = Path.Combine(work.Folder, "result.json");
            File.WriteAllText(image, "mock screenshot");
            File.WriteAllText(result, "mock output");
            string orphan = Path.Combine(root,Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(orphan);
            File.WriteAllText(Path.Combine(orphan,"lease"),"");
            File.WriteAllText(Path.Combine(orphan,"schema.json"),"mock schema");
            File.WriteAllText(Path.Combine(orphan,"instructions.txt"),"mock instructions");
            string untouched = Path.Combine(root,Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(untouched);
            File.WriteAllText(Path.Combine(untouched,"input.png"),"unrelated");
            CodexWorkspace.Recover(root);
            Assert(!Directory.Exists(orphan) && File.Exists(image) && File.Exists(result), "recover only inactive requests");
            Assert(File.Exists(Path.Combine(untouched,"input.png")), "unmarked folder preserved");
            using (File.Open(image,FileMode.Open,FileAccess.Read,FileShare.None))
            {
                work.Dispose();
                Assert(File.Exists(image) && !File.Exists(result), "locked screenshot does not block result cleanup");
            }
            CodexWorkspace.Recover(root);
            Assert(!Directory.Exists(work.Folder), "retry cleanup at next launch");
            var log = Path.Combine(root, "lesson-errors.log");
            File.WriteAllText(log, new string('x', 128*1024));
            LessonFailure.Record(new(FailureKind.Http,401,[1,3],0,111),root);
            var line = File.ReadAllLines(log).Single();
            Assert(File.Exists(log + ".1") && line.EndsWith(" Http http=401 sentences=1,3 retry=0 ms=111")
                && DateTimeOffset.TryParse(line.Split(' ')[0], out _), "metadata-only rotating diagnostic log");
            Console.WriteLine("PASS stale and locked CLI cleanup, unrelated folders and metadata-only log rotation");
        }
        finally { scratch.Delete(true); }
    }
}
