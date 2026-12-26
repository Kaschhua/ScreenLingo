using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenLingo.Engine;

namespace ScreenLingo.Checks;

internal static partial class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        try
        {
            if (args.Contains("headless") && args.Contains("--help"))
            {
                Console.WriteLine("--json --approval-policy");
                return 0;
            }
            if (args.Contains("--json") && Console.IsInputRedirected)
            {
                bool dsh=args.Contains("headless");
                var prompt=dsh ? Console.In.ReadToEnd() : args[Array.IndexOf(args,"--prompt")+1];
                bool image=dsh ? prompt.Contains("input.png") : args.Contains("--attach");
                Assert(dsh ? args.Contains("read-only") && args.Contains("never") : args.Contains("plan"),"permissions");
                Assert(image==File.Exists("input.png") && (!image || File.ReadAllBytes("input.png").Length==2),"attachment");
                string response=image ? PairsJson : NotesJson;
                Console.WriteLine(dsh ? JsonSerializer.Serialize(new {type="final",reason=new {kind="completed"},text=response})
                    : JsonSerializer.Serialize(new {response}));
                return 0;
            }
            if (args.Length == 0 && Environment.GetEnvironmentVariable("YIDU_CLI_PROTOCOL") == "1" && Console.IsInputRedirected)
            {
                using var request = JsonDocument.Parse(Console.ReadLine()!);
                var root = request.RootElement;
                Assert(root.GetProperty("prompt").GetString()!.Length > 0 &&
                    root.GetProperty("schema").ValueKind == JsonValueKind.Object, "adapter payload");
                var image = root.GetProperty("imageBase64");
                Assert(root.GetProperty("prompt").GetString()!.Contains("Alpha-123"),"CLI background on image and lesson");
                if (image.ValueKind == JsonValueKind.String && image.GetBytesFromBase64()[0] == 255)
                    Thread.Sleep(10000);
                Console.WriteLine(image.ValueKind == JsonValueKind.Null ? NotesJson : PairsJson);
                return 0;
            }
            if (args.Length == 1 && args[0] == "--live")
            {
                var samples = new[] { "雨が降りそうなので、傘を持っていこう。", "We missed the last train by two minutes.", "明日は\n晴れる" };
                var frames = samples.Select((s, i) => MakeFrame(s, i)).ToArray();
                LiveAsync(frames).GetAwaiter().GetResult();
            }
            else RunChecks(args);
            Console.WriteLine("PASS");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void Assert(bool check, string message)
    {
        if (!check) throw new InvalidOperationException(message);
    }

    private static byte[] MakeFrame(string source, int index)
    {
        var canvas = new Canvas { Background = index == 1 ? Brushes.DarkSlateBlue : Brushes.White };
        void Write(string text, int left, int top)
        {
            var label = new TextBlock { FontFamily = new FontFamily("Yu Gothic UI, Microsoft YaHei"),
                FontSize = 34, Foreground = index == 1 ? Brushes.White : Brushes.Black, Text = text };
            Canvas.SetLeft(label, left);
            Canvas.SetTop(label, top);
            canvas.Children.Add(label);
        }
        if (index == 2)
        {
            var cols = source.Split('\n');
            for (int col = 0; col < cols.Length; col++)
                for (int row = 0; row < cols[col].Length; row++)
                    Write(cols[col][row].ToString(), 90 - col * 60, 15 + row * 44);
        }
        else Write(source, 23, 22);
        return Render(canvas, index == 2 ? 155 : 785, index == 2 ? 170 : 96);
    }

    internal static byte[] Render(FrameworkElement element, int width, int height)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }

    private static async Task LiveAsync(byte[][] frames)
    {
        Console.WriteLine("CLI: " + CodexEngine.FindExecutable());
        var engine = new CodexEngine();
        for (int i = 0; i < frames.Length; i++)
        {
            var sw = Stopwatch.StartNew();
            var translation = await engine.TranslateAsync(frames[i], CancellationToken.None);
            Console.WriteLine($"{i+1} {sw.Elapsed.TotalSeconds:F2}s {translation.Lang} {translation.Source} => {translation.Zh}");
            if (i == 0)
            {
                sw.Restart();
                var lesson = await engine.ExplainAsync(translation, CancellationToken.None);
                Console.WriteLine($"Lesson {sw.Elapsed.TotalSeconds:F2}s " + string.Join(" / ", lesson.Segments.Select(s => s.Text + s.Reading)));
                foreach (var g in lesson.Grammar) Console.WriteLine(g);
                foreach (var w in lesson.Words) Console.WriteLine(w);
                Assert(lesson.Words.Length > 0 && lesson.Grammar.Length > 0 && lesson.Segments.Any(s => s.Reading.Length > 0), "Incomplete lesson");
            }
            else if (i == 1) Assert(translation.Lang == "en" && translation.Source.Contains("train"), "English");
            else Assert(translation.Source.Replace("\n","").Replace(" ","").Contains("明日は晴れる"), "Vertical text order");
        }
    }

    static partial void RunChecks(string[] args);
}
