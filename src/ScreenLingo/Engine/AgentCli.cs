using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ScreenLingo.Engine;

internal sealed record AgentCli(string Id = "codex", string Executable = "")
{
    public string Label => Id switch { "codex" => "Codex CLI", "claude" => "Claude Code", _ => "自定义 CLI" };

    public string Resolve()
    {
        if (Id == "codex") return CodexEngine.FindExecutable();
        if (Id == "claude")
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string[] paths = [Path.Combine(home, ".local", "bin", "claude.exe"),
                Path.Combine(roaming, "npm", "node_modules", "@anthropic-ai", "claude-code", "bin", "claude.exe")];
            foreach (var path in paths) if (File.Exists(path)) return path;
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
                if (Path.IsPathFullyQualified(dir) && File.Exists(Path.Combine(dir, "claude.exe")))
                    return Path.Combine(dir, "claude.exe");
            throw new TranslationException("未检测到 Claude Code，请先安装并登录。");
        }
        if (Id != "custom" || string.IsNullOrWhiteSpace(Executable) || !Path.IsPathFullyQualified(Executable)
            || !Executable.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)
            || !File.Exists(Executable))
            throw new TranslationException("请选择可信的 CLI 适配程序（.exe）。");
        return Executable;
    }

    public ITranslationEngine Create(string language) => Id == "codex"
        ? new CodexEngine(language) : new AgentProcess(this,language);
}

internal sealed class AgentProcess(AgentCli agent, string language) : ITranslationEngine
{
    public Task<Translation> TranslateAsync(byte[] png, CancellationToken token) =>
        Run(ModelOutput.PromptFor(language),ModelOutput.TranslationSchema,png,ModelOutput.ParseTranslation,token);

    public Task<Lesson> ExplainAsync(Translation translation, CancellationToken token, bool hasBasics = false)
    {
        var (prompt,schema) = ModelOutput.LessonRequest(translation,hasBasics);
        return Run(prompt,schema,null,s => ModelOutput.ParseLesson(s,translation),token);
    }

    internal static string Input(bool claude, string prompt, string schema, byte[]? image)
    {
        if (!claude)
            return JsonSerializer.Serialize(new { prompt, schema = JsonSerializer.Deserialize<JsonElement>(schema), imageBase64 = image });
        object text = new { type = "text", text = "仅返回符合以下 JSON Schema 的 JSON 对象，不要代码围栏。\n"+schema+"\n"+prompt };
        object[] content = image == null ? [text] :
            [new { type="image", source=new { type="base64", media_type="image/png", data=image } }, text];
        return JsonSerializer.Serialize(new { type="user", message=new { role="user", content } });
    }

    internal static string ClaudeResult(string events)
    {
        using var reader = new StringReader(events);
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var json = JsonDocument.Parse(line);
            var root = json.RootElement;
            if (root.TryGetProperty("type",out var type) && type.GetString()=="result")
            {
                if (root.TryGetProperty("is_error",out var error) && error.ValueKind == JsonValueKind.True)
                    throw new TranslationException("Claude Code 请求失败，请检查登录状态和账户额度。");
                return root.GetProperty("result").GetString() ?? throw new JsonException();
            }
        }
        throw new JsonException();
    }

    private Task<T> Run<T>(string prompt, string schema, byte[]? png, Func<string,T> parse, CancellationToken token)
        => Task.Run(async () =>
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));
        var ct = deadline.Token;
        try
        {
            using var work = new CodexWorkspace();
            var utf8 = new UTF8Encoding(false);
            var start = new ProcessStartInfo(agent.Resolve())
            {
                WorkingDirectory = work.Folder, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = utf8, StandardOutputEncoding = utf8
            };
            bool claude = agent.Id == "claude";
            if (claude)
                foreach (var arg in new[] { "-p","--input-format","stream-json","--output-format","stream-json",
                    "--verbose","--tools","","--strict-mcp-config","--disable-slash-commands",
                    "--setting-sources","","--no-session-persistence" })
                    start.ArgumentList.Add(arg);
            else start.Environment["YIDU_CLI_PROTOCOL"] = "1";
            var input = Input(claude,prompt,schema,png);
            ct.ThrowIfCancellationRequested();
            using var process = Process.Start(start) ?? throw new TranslationException("无法启动 CLI。");
            using var registration = ct.Register(() => Stop(process));
            try
            {
                var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null,ct);
                var write = SendInput(process,input,ct);
                var output = new StringBuilder();
                char[] buffer = new char[8192];
                int read;
                while ((read = await process.StandardOutput.ReadAsync(buffer.AsMemory(),ct)) != 0)
                {
                    if (output.Length + read > 2097152) throw new TranslationException("CLI 返回内容过长。");
                    output.Append(buffer,0,read);
                }
                await Task.WhenAll(write,stderr,process.WaitForExitAsync(ct));
                ct.ThrowIfCancellationRequested();
                if (process.ExitCode != 0) throw new TranslationException($"{agent.Label} 执行失败，请检查登录状态、版本和图片支持。");
                return parse(claude ? ClaudeResult(output.ToString()) : output.ToString());
            }
            finally
            {
                Stop(process);
            }
        }
        catch (Exception) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            throw new TranslationException($"{agent.Label} 请求超过 90 秒。", LessonRetry.Timeout) { Kind=FailureKind.CliTimeout };
        }
        catch (TranslationException) { throw; }
        catch (Exception ex) when (ex is IOException or Win32Exception or UnauthorizedAccessException)
        {
            throw new TranslationException($"无法与 {agent.Label} 通信，请检查程序路径和运行权限。");
        }
        catch (Exception) { throw new TranslationException($"{agent.Label} 未返回预期的 JSON 结果。",LessonRetry.Transient); }
    }, token);

    private static void Stop(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree:true); }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
    }

    private static async Task SendInput(Process process, string input, CancellationToken ct)
    {
        await process.StandardInput.WriteLineAsync(input.AsMemory(),ct);
        process.StandardInput.Close();
    }
}
