using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScreenLingo.Study;

internal sealed record ArchiveItem(bool Grammar, string Language, string Name, string Reading,
    string Pos, string Meaning, int Level, string Memo, string Created, List<Context> Examples)
{
    [JsonIgnore] internal string Key => Bookmark.Identity(Language, Name, Reading, Pos);
}

internal sealed record BookArchive(int Format, DateTimeOffset SavedAt, List<ArchiveItem> Items)
{
    internal const int MaxBytes = 64 * 1024 * 1024;
    internal int Words => Items.Count(x => !x.Grammar);
    internal int Grammar => Items.Count - Words;
    internal int Examples => Items.Sum(x => x.Examples.Count);
    internal string Summary => $"{Words} 个单词 · {Grammar} 条语法 · {Examples} 条语境";

    private static readonly JsonSerializerOptions Options = new() {
        MaxDepth = 12, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
        AllowDuplicateProperties = false
    };

    internal static BookArchive Load(string file)
    {
        using var stream = File.OpenRead(file);
        if (stream.Length > MaxBytes) throw new InvalidDataException("此备份超过 64 MB 上限。");
        try
        {
            var archive = JsonSerializer.Deserialize<BookArchive>(stream, Options);
            if (archive == null) throw new InvalidDataException("备份内容为空。");
            archive.Validate();
            return archive;
        }
        catch (JsonException ex) { throw new InvalidDataException("文件格式不正确，请选择译读的完整 JSON 备份。", ex); }
    }

    private static void Require(bool valid)
    {
        if (!valid) throw new InvalidDataException("学习数据字段缺失、过长、重复或格式有误。未写入数据。");
    }

    private static bool Date(string text) => DateTime.TryParseExact(text, "yyyy-MM-dd HH:mm:ss",
        CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    private static bool Valid(params string[] fields) =>
        fields.All(s => s != null && s.Length <= 65536 && !s.Contains('\0'));

    internal void Validate()
    {
        if (Format != 1) throw new InvalidDataException("不支持此备份版本，请检查文件或升级译读。");
        Require(SavedAt != default && Items.Count <= 100000);
        var keys = new HashSet<(bool, string)>();
        foreach (var item in Items)
        {
            if (item is null) throw new InvalidDataException("备份含空条目。");
            Require(item.Language is "ja" or "en" or "mixed" or "other" && item.Level is >= 0 and <= 2 &&
                Valid(item.Name, item.Reading, item.Pos, item.Meaning, item.Memo) && Date(item.Created) &&
                !string.IsNullOrWhiteSpace(item.Name) && item.Examples.Count > 0 &&
                (!item.Grammar || (item.Reading == "" && item.Pos == "" && item.Meaning == "")) &&
                keys.Add((item.Grammar, item.Key)));
            var seen = new HashSet<(string, string)>();
            foreach (var e in item.Examples)
            {
                if (e is null) throw new InvalidDataException("备份含空语境。");
                Require(Valid(e.Original, e.Translation, e.Fragment, e.Note, e.Pattern, e.Example, e.ExampleZh) &&
                    Date(e.Created) && e.Original.Length > 0 && e.Fragment.Length > 0 && e.Note.Length > 0 &&
                    e.Translation.Length > 0 && (item.Grammar ? e.Pattern.Length > 0 && (e.Example == "") == (e.ExampleZh == "")
                    : e.Pattern == "" && e.Example == "" && e.ExampleZh == "") && seen.Add((e.Original, e.Fragment)));
            }
        }
    }

    internal byte[] Encode()
    {
        Validate();
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(this, Options);
        if (bytes.Length > MaxBytes) throw new InvalidDataException("备份超过 64 MB，未写入。");
        return bytes;
    }

    internal bool SameData(BookArchive other) =>
        JsonSerializer.SerializeToUtf8Bytes(Items, Options).AsSpan().SequenceEqual(
            JsonSerializer.SerializeToUtf8Bytes(other.Items, Options));
}

internal sealed record ImportPlan(BookArchive Before, BookArchive After, bool Replace,
    int AddedWords, int AddedGrammar, int AddedExamples, int Duplicates, int Conflicts)
{
    private const string Separator = "\n\n【来自备份】\n";
    private static string Combine(string local, string incoming)
    {
        if (local == "" || local == incoming) return incoming;
        if (incoming == "") return local;
        return string.Join(Separator, local.Split(Separator).Concat(incoming.Split(Separator)).Distinct());
    }
    private static string Earlier(string a, string b) => string.CompareOrdinal(a,b) <= 0 ? a : b;

    internal static ImportPlan Create(BookArchive local, BookArchive incoming, bool replace, bool useIncoming)
    {
        incoming.Validate();
        var results = local.Items.ToDictionary(x => (x.Grammar, x.Key));
        int words = 0, grammar = 0, examples = 0, repeats = 0, conflicts = 0;
        foreach (var item in incoming.Items)
        {
            var key = (item.Grammar, item.Key);
            if (!results.TryGetValue(key, out var old))
            {
                results.Add(key, item);
                if (item.Grammar) grammar++; else words++;
                examples += item.Examples.Count;
                continue;
            }
            repeats++;
            var contexts = old.Examples.ToDictionary(e => (e.Original, e.Fragment));
            string memo = Combine(old.Memo, item.Memo);
            bool conflict = old.Level != item.Level || (old.Memo.Length > 0 && memo != old.Memo);
            foreach (var e in item.Examples)
            {
                var pair = (e.Original, e.Fragment);
                if (contexts.TryAdd(pair, e)) { examples++; continue; }
                var saved = contexts[pair];
                // Preserve different explanations for the very same source and fragment.
                string note = Combine(saved.Note, e.Note);
                conflict |= note != saved.Note;
                contexts[pair] = saved with { Note = note, Created = Earlier(saved.Created,e.Created),
                    Example = saved.Example == "" ? e.Example : saved.Example,
                    ExampleZh = saved.Example == "" ? e.ExampleZh : saved.ExampleZh };
            }
            if (conflict) conflicts++;
            results[key] = old with { Level = useIncoming ? item.Level : old.Level, Memo = memo,
                Created = Earlier(old.Created, item.Created), Examples = contexts.Values.ToList() };
        }
        var after = replace ? incoming : new BookArchive(1, DateTimeOffset.Now, results.Values.ToList());
        after.Validate();
        return new(local, after, replace, words, grammar, examples, repeats, conflicts);
    }
}
