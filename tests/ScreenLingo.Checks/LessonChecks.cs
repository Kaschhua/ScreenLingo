using System;
using System.Linq;
using System.Text.Json;
using ScreenLingo.Engine;

namespace ScreenLingo.Checks;

internal static class LessonChecks
{
    private static void Check(bool pass, string label)
    {
        if (!pass) throw new InvalidOperationException("讲解测试未通过：" + label);
    }

    public static void Run()
    {
        Check(ModelOutput.LessonPromptFor(false).Contains("小白") &&
            ModelOutput.LessonPromptFor(true).Contains("具有一定基础"), "讲解水平");
        using var schema = JsonDocument.Parse(ModelOutput.LessonSchema);
        foreach (string name in new[] { "grammar", "words" })
        {
            var item = schema.RootElement.GetProperty("properties").GetProperty(name).GetProperty("items");
            var fields = item.GetProperty("properties");
            var required = item.GetProperty("required").EnumerateArray().Select(x => x.GetString()).ToHashSet();
            Check(!item.GetProperty("additionalProperties").GetBoolean() &&
                required.SetEquals(fields.EnumerateObject().Select(x => x.Name)) &&
                fields.GetProperty("level").GetProperty("enum").EnumerateArray()
                    .Select(x => x.GetString()).ToHashSet().SetEquals(["basic", "focus"]), "严格等级结构");
            if (name == "grammar")
                Check(required.Contains("canonical") && required.Contains("example") && required.Contains("exampleZh"), "语法规范形式与例句");
        }

        var translation = new Translation("I can swim.", "我会游泳。", "en");
        var lesson = ModelOutput.ParseLesson("""
            {"segments":[],"grammar":[
              {"quote":"can swim","pattern":"can + 动词","canonical":"can + V","note":"表示能力。","level":"basic",
               "example":"She can sing.","exampleZh":"她会唱歌。"},
              {"quote":"I","pattern":"主语","note":"指说话人。","example":"I ran.","level":"easy"},
              {"quote":"swim","pattern":"动词原形","note":"接在 can 后。","example":{},"exampleZh":"会跑。","level":[]}
            ],"words":[
              {"surface":"I","lemma":"I","reading":"","pos":"代词","meaning":"我"},
              {"surface":"can","lemma":"can","reading":"","pos":"情态动词","meaning":"会","level":42},
              {"surface":"swim","lemma":"swim","reading":"","pos":"动词","meaning":"游泳","level":"unknown"}
            ]}
            """, translation);
        Check(lesson.Grammar.Length == 3 && lesson.Grammar[0] is
            { Canonical: "can + V", Example: "She can sing.", ExampleZh: "她会唱歌。", Level: "basic" }, "英文例句配对");
        Check(lesson.Grammar[1].Canonical == "", "旧讲解兼容");
        Check(lesson.Grammar.Skip(1).All(g => g is { Example: "", ExampleZh: "", Level: "focus" }) &&
            lesson.Words.Length == 3 && lesson.Words.All(w => w.Level == "focus"), "异常字段降级");

        var partial = ModelOutput.ParseLesson("""
            {"segments":false, "grammar":[null,{"quote":"can","pattern":[],"note":"不能解析"},
              {"quote":"can swim","pattern":"can + 动词","note":"表示能力。"}],
              "words":[{"surface":{}}, {"surface":"swim","lemma":"swim","reading":"","pos":"动词","meaning":"游泳"}]}
            """, translation);
        Check(partial.Grammar.Single().Quote == "can swim" && partial.Words.Single().Lemma == "swim" &&
            partial.Segments.Single().Text == translation.Source, "跳过错误条目并保留其余讲解");

        object[] cases =
        [
            new { quote = "can", pattern = "can", note = "表示能力。" },
            new { quote = "can", pattern = "can", note = "表示能力。", exampleZh = "她会唱歌。" },
            new { quote = "can", pattern = "can", note = "表示能力。", example = "She can sing.", exampleZh = "  ", level = (string?)null },
            new { quote = "can", pattern = "can", note = "表示能力。", example = "She can sing.", exampleZh = false }
        ];
        foreach (var point in cases)
        {
            string response = JsonSerializer.Serialize(new { grammar = new[] { point } });
            var legacy = ModelOutput.ParseLesson(response, translation);
            Check(legacy.Grammar.Single() == new GrammarPoint("can", "can", "表示能力。"), "旧讲解与不完整例句");
        }
    }
}
