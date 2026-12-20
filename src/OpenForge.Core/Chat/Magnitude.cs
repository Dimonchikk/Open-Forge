// Open Forge — Magnitude: другий рушій поруч з Ollama (https://magnitude.dev, Apache-2.0).
// Він розкладає великі MoE-моделі між відеокартою, оперативною пам'яттю й SSD, тож на 8 ГБ відеопам'яті
// запускаються моделі на кшталт 35B-A3B. Працює на цьому ж ПК: http://127.0.0.1:10100, OpenAI-сумісний API
// (/inference/v1/models і /inference/v1/chat/completions), ключ для локальних запитів не потрібен.
// У списку моделей Open Forge моделі Magnitude мають префікс «magnitude/», за ним і обирається рушій.
using System.Diagnostics;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OpenForge.Core.Ollama;
using OpenForge.Core.Storage;

namespace OpenForge.Core.Chat;

public static class Magnitude
{
    public const string Prefix = "magnitude/";
    public const string Site = "https://magnitude.dev/download";

    static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        BaseAddress = new Uri("http://127.0.0.1:10100"),
        Timeout = Timeout.InfiniteTimeSpan,
    };

    public static bool IsMagnitude(string model) => model.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    static string IdOf(string model) => IsMagnitude(model) ? model[Prefix.Length..] : model;

    /// <summary>Програма Magnitude (настільна), якщо встановлена.</summary>
    public static string? AppPath
    {
        get
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Magnitude");
            if (!Directory.Exists(dir)) return null;
            return Directory.EnumerateFiles(dir, "*.exe").FirstOrDefault(f =>
                Path.GetFileNameWithoutExtension(f).Equals("Magnitude", StringComparison.OrdinalIgnoreCase))
                ?? Directory.EnumerateFiles(dir, "*.exe").FirstOrDefault(f => !Path.GetFileName(f).StartsWith("unins", StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>Чи встановлено Magnitude (програма чи командний рядок).</summary>
    public static bool Installed =>
        AppPath != null ||
        Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".magnitude"));

    // ── Де Magnitude зберігає моделі (ключ «modelsDirectory» у %USERPROFILE%\.magnitude\config.json) ──

    static string ConfigFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".magnitude", "config.json");

    public static string DefaultModelsDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".magnitude", "models");

    /// <summary>Папка для моделей Magnitude поруч з усім іншим Open Forge (той самий диск, що й моделі Ollama).</summary>
    public static string OurModelsDir => Path.Combine(DataLocation.Current, "magnitude-models");

    /// <summary>Куди Magnitude зараз зберігає моделі.</summary>
    public static string ModelsDir
    {
        get
        {
            try
            {
                if (File.Exists(ConfigFile) && JsonNode.Parse(File.ReadAllText(ConfigFile))?["modelsDirectory"]?.GetValue<string>() is { Length: > 0 } dir
                    && Path.IsPathRooted(dir))
                    return dir;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }
            return DefaultModelsDir;
        }
    }

    public static bool UsesOurFolder => DataLocation.Same(ModelsDir, OurModelsDir);

    /// <summary>
    /// Зберігати моделі Magnitude в папці даних Open Forge: вже завантажені переносяться туди,
    /// а в config.json записується «modelsDirectory» (інші налаштування Magnitude не змінюються).
    /// Magnitude має бути закритий — нова папка діє з наступного запуску.
    /// </summary>
    public static async Task UseOurFolderAsync(IProgress<MoveProgress>? progress, CancellationToken ct)
    {
        string from = ModelsDir, to = OurModelsDir;
        Directory.CreateDirectory(to);
        if (!DataLocation.Same(from, to) && Directory.Exists(from))
            await DataLocation.MoveTreeAsync(from, to, [], progress, ct).ConfigureAwait(false);

        JsonObject config;
        try { config = File.Exists(ConfigFile) ? JsonNode.Parse(File.ReadAllText(ConfigFile)) as JsonObject ?? new JsonObject() : new JsonObject(); }
        catch (JsonException) { config = new JsonObject(); }
        config["modelsDirectory"] = to;
        Directory.CreateDirectory(Path.GetDirectoryName(ConfigFile)!);
        File.WriteAllText(ConfigFile, config.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Чи працює служба Magnitude.</summary>
    public static async Task<bool> RunningAsync(CancellationToken ct = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(1.5));
            using var r = await Http.GetAsync("/health", cts.Token).ConfigureAwait(false);
            return r.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return false; }
    }

    /// <summary>Моделі Magnitude з префіксом «magnitude/», або null, якщо Magnitude не запущено чи вимкнено.</summary>
    public static async Task<List<string>?> ModelsAsync(CancellationToken ct = default)
    {
        if (!SettingsStore.Current.UseMagnitude) return null;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            string json = await Http.GetStringAsync("/inference/v1/models", cts.Token).ConfigureAwait(false);
            var list = new List<string>();
            if (JsonNode.Parse(json)?["data"] is JsonArray data)
                foreach (var m in data)
                    if (m?["id"]?.GetValue<string>() is { Length: > 0 } id) list.Add(Prefix + id);
            return list;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Можливості моделі Magnitude: інструменти — так (Magnitude вирівнює формати), картинки — за назвою.</summary>
    public static ModelAbilities Abilities(string model)
    {
        string id = IdOf(model).ToLowerInvariant();
        bool vision = id.Contains("vl") || id.Contains("vision") || id.Contains("gemma") || id.Contains("llava");
        return new ModelAbilities(false, vision, true, 0, []);
    }

    // ── Розмова (OpenAI Chat Completions, потоком) ──

    static JsonArray Messages(IEnumerable<ChatTurn> turns)
    {
        var arr = new JsonArray();
        var pendingIds = new Queue<string>();
        int n = 0;
        foreach (var t in turns)
        {
            var o = new JsonObject { ["role"] = t.Role };
            if (t.Images is { Count: > 0 })
            {
                var parts = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = t.Content } };
                foreach (string img in t.Images)
                    parts.Add(new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = "data:image/png;base64," + img } });
                o["content"] = parts;
            }
            else o["content"] = t.Content;

            if (t.ToolCalls is { Count: > 0 })
            {
                var calls = new JsonArray();
                foreach (var c in t.ToolCalls)
                {
                    string id = "call_" + (++n);
                    pendingIds.Enqueue(id);
                    calls.Add(new JsonObject
                    {
                        ["id"] = id,
                        ["type"] = "function",
                        ["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = c.Arguments.ToJsonString() },
                    });
                }
                o["tool_calls"] = calls;
            }
            if (t.Role == "tool")
            {
                o["tool_call_id"] = pendingIds.Count > 0 ? pendingIds.Dequeue() : "call_" + (++n);
                if (t.ToolName != null) o["name"] = t.ToolName;
            }
            arr.Add(o);
        }
        return arr;
    }

    public static async IAsyncEnumerable<ChatChunk> StreamAsync(string model, IEnumerable<ChatTurn> turns, ChatOptions options,
        JsonArray? tools, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var body = new JsonObject
        {
            ["model"] = IdOf(model),
            ["messages"] = Messages(turns),
            ["stream"] = true,
            ["temperature"] = options.Temperature,
            ["stream_options"] = new JsonObject { ["include_usage"] = true },
        };
        if (tools is { Count: > 0 }) body["tools"] = tools.DeepClone();
        if (options.Think is string level) body["reasoning_effort"] = level;

        using var request = new HttpRequestMessage(HttpMethod.Post, "/inference/v1/chat/completions")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        HttpResponseMessage response;
        try
        {
            response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            throw new FriendlyException("Magnitude не запущено. Відкрий програму Magnitude (або виконай «magnitude serve») і спробуй ще раз.");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                string? error = null;
                try { error = JsonNode.Parse(text)?["error"]?["message"]?.GetValue<string>() ?? JsonNode.Parse(text)?["error"]?.GetValue<string>(); }
                catch (Exception e) when (e is JsonException or InvalidOperationException) { }
                string message = error ?? (text.Trim().Length is > 0 and < 300 ? text.Trim() : $"помилка {(int)response.StatusCode}");
                throw new FriendlyException("Magnitude: " + message);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var clock = Stopwatch.StartNew();
            double firstToken = -1;
            int promptTokens = 0, answerTokens = 0, pieces = 0;
            var calls = new SortedDictionary<int, (StringBuilder Name, StringBuilder Args)>();

            while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
            {
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                string data = line[5..].Trim();
                if (data == "[DONE]") break;
                JsonNode? node;
                try { node = JsonNode.Parse(data); }
                catch (JsonException) { continue; }
                if (node?["usage"] is JsonObject usage)
                {
                    promptTokens = usage["prompt_tokens"]?.GetValue<int>() ?? promptTokens;
                    answerTokens = usage["completion_tokens"]?.GetValue<int>() ?? answerTokens;
                }
                if (node?["choices"] is not JsonArray { Count: > 0 } choices || choices[0]?["delta"] is not JsonObject delta) continue;

                string? content = delta["content"]?.GetValue<string>();
                string? thinking = delta["reasoning_content"]?.GetValue<string>() ?? delta["reasoning"]?.GetValue<string>();
                if (delta["tool_calls"] is JsonArray tc)
                    foreach (var c in tc)
                    {
                        int index = c?["index"]?.GetValue<int>() ?? calls.Count;
                        if (!calls.TryGetValue(index, out var acc)) calls[index] = acc = (new StringBuilder(), new StringBuilder());
                        acc.Name.Append(c?["function"]?["name"]?.GetValue<string>());
                        acc.Args.Append(c?["function"]?["arguments"]?.GetValue<string>());
                    }
                if (content is { Length: > 0 } || thinking is { Length: > 0 })
                {
                    if (firstToken < 0) firstToken = clock.Elapsed.TotalSeconds;
                    pieces++;
                    yield return new ChatChunk(content, thinking, null, false);
                }
            }

            List<ToolCall>? toolCalls = null;
            foreach (var (_, acc) in calls)
            {
                if (acc.Name.Length == 0) continue;
                JsonObject args;
                try { args = JsonNode.Parse(acc.Args.Length == 0 ? "{}" : acc.Args.ToString()) as JsonObject ?? new JsonObject(); }
                catch (JsonException) { args = new JsonObject(); }
                (toolCalls ??= []).Add(new ToolCall(acc.Name.ToString(), args));
            }
            if (answerTokens == 0) answerTokens = pieces;
            double seconds = firstToken < 0 ? 0 : clock.Elapsed.TotalSeconds - firstToken;
            yield return new ChatChunk(null, null, toolCalls, true, promptTokens, answerTokens, seconds > 0.05 ? answerTokens / seconds : 0);
        }
    }
}
