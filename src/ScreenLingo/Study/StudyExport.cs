using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace ScreenLingo.Study;

internal static class StudyExport
{
    private static string Cell(string value)
    {
        var trimmed = value.TrimStart().TrimStart('\uFEFF').TrimStart();
        if (trimmed.Length > 0 && "=+-@＝＋－＠".Contains(trimmed[0]) ||
            value.StartsWith('\t') || value.StartsWith('\r') || value.StartsWith('\n'))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    internal static void Csv(string file, BookArchive data, bool details)
    {
        StudyBook.AtomicWrite(file, stream =>
        {
            using var writer = new StreamWriter(stream, new UTF8Encoding(true), leaveOpen:true);
            void Row(params string[] cells) => writer.WriteLine(string.Join(",",cells.Select(Cell)));
            string[] headers = ["类别","语言","词条","读音","词性","释义或讲解","掌握程度","笔记","收藏时间 UTC","语境数"];
            if (details) headers = [..headers,"原句","译文","实际形式","语法结构","本句讲解","补充例句","补充译文","语境时间 UTC"];
            Row(headers);
            foreach (var item in data.Items)
            {
                var contexts = item.Examples.AsEnumerable().Reverse().OrderByDescending(e => e.Created, StringComparer.Ordinal).ToArray();
                string level = item.Level switch { 1 => "熟悉", 2 => "已掌握", _ => "陌生" };
                string[] common = [item.Grammar ? "语法" : "单词", item.Language, item.Name, item.Reading, item.Pos,
                    item.Grammar ? contexts[0].Note : item.Meaning, level, item.Memo, item.Created, contexts.Length.ToString()];
                if (!details) Row(common);
                else foreach (var e in contexts)
                    Row([..common,e.Original,e.Translation,e.Fragment,e.Pattern,e.Note,e.Example,e.ExampleZh,e.Created]);
            }
        });
    }

    private static string Html(string value) => WebUtility.HtmlEncode(value)
        .ReplaceLineEndings("<br>").Replace("\t","&#9;");

    internal static void Anki(string file, BookArchive data, bool blank)
    {
        StudyBook.AtomicWrite(file, stream =>
        {
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen:true);
            writer.WriteLine("#separator:tab");
            writer.WriteLine("#html:true");
            foreach (var item in data.Items)
            {
                var contexts = item.Examples.AsEnumerable().Reverse().OrderByDescending(e => e.Created, StringComparer.Ordinal).ToArray();
                foreach (var e in blank ? contexts : contexts.Take(1))
                {
                    int start = e.Original.IndexOf(e.Fragment, StringComparison.Ordinal);
                    bool unique = start >= 0 && e.Original.LastIndexOf(e.Fragment, StringComparison.Ordinal) == start;
                    string front = blank && unique
                        ? Html(e.Original[..start] + " ＿＿＿ " + e.Original[(start+e.Fragment.Length)..]) + "<br>" + Html(e.Translation)
                        : "<b>" + Html(item.Name) + "</b><br>" + Html(e.Original);
                    var lines = new[] { item.Name, item.Reading, item.Pos, e.Pattern, e.Note, e.Original,
                        e.Translation, e.Example, e.ExampleZh, item.Memo };
                    string back = string.Join("<br>", lines.Where(x => x.Length > 0).Select(Html));
                    writer.WriteLine("<div>" + front + "</div>\t" + back);
                }
            }
        });
    }
}
