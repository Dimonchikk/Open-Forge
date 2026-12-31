// Open Forge — розмова з моделлю через /api/chat Ollama: відповідь приходить шматочками (stream),
// окремо — міркування («thinking») і виклики інструментів (для агента). Плюс /api/show — що вміє модель.
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OpenForge.Core.Ollama;

namespace OpenForge.Core.Chat;

/// <summary>Одне повідомлення, що йде в модель.</summary>
public sealed class ChatTurn
{
    public ChatTurn(string role, string content)
    {
        Role = role;
        Content = content;
    }

    /// <summary>system, user, assistant або tool.</summary>
    public string Role { get; }
    public string Content { get; }

    /// <summary>Картинки (base64) — лише для моделей, що бачать зображення.</summary>
    public IReadOnlyList<string>? Images { get; init; }

    /// <summary>Виклики інструментів, які зробила модель (щоб наступний запит бачив, що вона просила).</summary>
    public IReadOnlyList<ToolCall>? ToolCalls { get; init; }

    /// <summary>Для role=tool: назва інструмента, чию відповідь повертаємо.</summary>
    public string? ToolName { get; init; }

    internal JsonObject ToJson()
    {
        var o = new JsonObject { ["role"] = Role, ["content"] = Content };
        if (Images is { Count: > 0 }) o["images"] = new JsonArray(Images.Select(i => (JsonNode)JsonValue.Create(i)!).ToArray());
        if (ToolCalls is { Count: > 0 })
            o["tool_calls"] = new JsonArray(ToolCalls.Select(c => (JsonNode)new JsonObject
            {
                ["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = c.Arguments.DeepClone() },
            }).ToArray());
        if (ToolName != null) o["tool_name"] = ToolName;
        return o;
    }
}

/// <summary>Модель просить викликати інструмент: назва й аргументи.</summary>
public sealed record ToolCall(string Name, JsonObject Arguments)
{
    public string Arg(string name) => Arguments[name] is JsonValue v && v.TryGetValue(out string? s) ? s ?? "" : Arguments[name]?.ToJsonString() ?? "";
}

/// <summary>Шматочок відповіді. Done=true — останній, з лічильниками.</summary>
public sealed record ChatChunk(string? Content, string? Thinking, IReadOnlyList<ToolCall>? ToolCalls, bool Done,
    int PromptTokens = 0, int AnswerTokens = 0, double TokensPerSecond = 0)
{
    /// <summary>Модель зациклилась (повторювала одне й те саме) — відповідь зупинено. Текст варто обрізати RepetitionGuard.TrimLoop.</summary>
    public bool Looped { get; init; }
}

/// <summary>Параметри відповіді.</summary>
public sealed record ChatOptions
{
    /// <summary>Пам'ять розмови (вікно контексту) в токенах.</summary>
    public int ContextSize { get; init; } = 8192;
    public double Temperature { get; init; } = 0.7;

    /// <summary>null — як вирішить модель; true/false — міркувати чи ні; "low"/"medium"/"high" — рівень (GPT-OSS).</summary>
    public object? Think { get; init; }
}

/// <summary>Що вміє встановлена модель (з /api/show).</summary>
public sealed record ModelAbilities(bool Thinking, bool Vision, bool Tools, int ContextLength, IReadOnlyList<string> ThinkLevels);

public static class OllamaChat
{
    static readonly Dictionary<string, ModelAbilities> AbilityCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Надіслати розмову й отримувати відповідь шматочками.</summary>
    public static async IAsyncEnumerable<ChatChunk> StreamAsync(string model, IEnumerable<ChatTurn> messages, ChatOptions options,
        JsonArray? tools = null, [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (Magnitude.IsMagnitude(model))
        {
            await foreach (var chunk in Magnitude.StreamAsync(model, messages, options, tools, ct).ConfigureAwait(false))
                yield return chunk;
            yield break;
        }

        var body = new JsonObject
        {
            ["model"] = model,
            ["messages"] = new JsonArray(messages.Select(m => (JsonNode)m.ToJson()).ToArray()),
            ["stream"] = true,
            ["options"] = new JsonObject
            {
                ["num_ctx"] = options.ContextSize,
                ["temperature"] = options.Temperature,
            },
        };
        if (tools is { Count: > 0 }) body["tools"] = tools.DeepClone();
        switch (options.Think)
        {
            case bool b: body["think"] = b; break;
            case string s: body["think"] = s; break;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/chat")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        HttpResponseMessage response;
        try
        {
            response = await OllamaClient.Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException e)
        {
            throw new FriendlyException("Ollama не відповідає. Запусти її кнопкою вгорі праворуч і спробуй ще раз. (" + e.Message + ")");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                throw new FriendlyException(Friendly(ErrorOf(text) ?? response.ReasonPhrase ?? "помилка " + (int)response.StatusCode, model));
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            // Захист від зациклення: раз на ~200 нових символів перевіряємо, чи модель не повторює одне й те саме.
            var said = new StringBuilder();
            var thought = new StringBuilder();
            int checkedSaid = 0, checkedThought = 0;
            while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
            {
                if (line.Length == 0) continue;
                JsonNode? node;
                try { node = JsonNode.Parse(line); }
                catch (JsonException) { continue; }
                if (node is not JsonObject d) continue;

                if (d["error"]?.GetValue<string>() is { } error) throw new FriendlyException(Friendly(error, model));

                var msg = d["message"] as JsonObject;
                string? content = msg?["content"]?.GetValue<string>();
                string? thinking = msg?["thinking"]?.GetValue<string>();
                List<ToolCall>? calls = null;
                if (msg?["tool_calls"] is JsonArray arr)
                {
                    calls = new List<ToolCall>();
                    foreach (var c in arr)
                    {
                        if (c?["function"] is not JsonObject f) continue;
                        string name = f["name"]?.GetValue<string>() ?? "";
                        var args = f["arguments"] switch
                        {
                            JsonObject o => (JsonObject)o.DeepClone(),
                            JsonValue v when v.TryGetValue(out string? s) && JsonNode.Parse(s) is JsonObject parsed => parsed,
                            _ => new JsonObject(),
                        };
                        calls.Add(new ToolCall(name, args));
                    }
                }

                if (content is { Length: > 0 }) said.Append(content);
                if (thinking is { Length: > 0 }) thought.Append(thinking);
                bool looped = false;
                if (said.Length - checkedSaid >= 200)
                {
                    checkedSaid = said.Length;
                    looped = RepetitionGuard.IsLooping(said.ToString());
                }
                if (!looped && thought.Length - checkedThought >= 200)
                {
                    checkedThought = thought.Length;
                    looped = RepetitionGuard.IsLooping(thought.ToString());
                }
                if (looped)
                {
                    // Віддати останній шматочок і зупинити: закрите з'єднання зупиняє й саму генерацію в Ollama.
                    if (!string.IsNullOrEmpty(content) || !string.IsNullOrEmpty(thinking))
                        yield return new ChatChunk(content, thinking, null, false);
                    yield return new ChatChunk(null, null, null, true) { Looped = true };
                    yield break;
                }

                bool done = d["done"]?.GetValue<bool>() == true;
                if (done)
                {
                    int prompt = (int)(d["prompt_eval_count"]?.GetValue<long>() ?? 0);
                    int answer = (int)(d["eval_count"]?.GetValue<long>() ?? 0);
                    long ns = d["eval_duration"]?.GetValue<long>() ?? 0;
                    yield return new ChatChunk(content, thinking, calls, true, prompt, answer, ns > 0 ? answer / (ns / 1e9) : 0);
                    yield break;
                }
                if (!string.IsNullOrEmpty(content) || !string.IsNullOrEmpty(thinking) || calls is { Count: > 0 })
                    yield return new ChatChunk(content, thinking, calls, false);
            }
        }
    }

    /// <summary>Отримати всю відповідь одним рядком (для коротких службових запитів: назва чату, стискання).</summary>
    public static async Task<string> CompleteAsync(string model, IEnumerable<ChatTurn> messages, ChatOptions options, CancellationToken ct = default)
    {
        var sb = new StringBuilder();
        await foreach (var chunk in StreamAsync(model, messages, options with { Think = false }, null, ct).ConfigureAwait(false))
            sb.Append(chunk.Content);
        return sb.ToString().Trim();
    }

    /// <summary>Що вміє модель. Якщо Ollama не відповіла — оцінка з каталогу (без кешу).</summary>
    public static async Task<ModelAbilities> AbilitiesAsync(string model, CancellationToken ct = default)
    {
        if (Magnitude.IsMagnitude(model)) return Magnitude.Abilities(model);
        lock (AbilityCache)
            if (AbilityCache.TryGetValue(model, out var cached)) return cached;

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(8));
            using var response = await OllamaClient.Http.PostAsync("/api/show",
                new StringContent(new JsonObject { ["model"] = model }.ToJsonString(), Encoding.UTF8, "application/json"), cts.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var d = JsonNode.Parse(await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false)) as JsonObject;
            var caps = (d?["capabilities"] as JsonArray)?.Select(c => c?.GetValue<string>() ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
            int context = 0;
            if (d?["model_info"] is JsonObject info)
                foreach (var (key, value) in info)
                    if (key.EndsWith(".context_length", StringComparison.Ordinal) && value is JsonValue v && v.TryGetValue(out long len))
                        context = (int)Math.Min(len, int.MaxValue);
            var levels = new List<string>();
            if (model.Contains("gpt-oss", StringComparison.OrdinalIgnoreCase)) levels.AddRange(["low", "medium", "high"]);
            var result = new ModelAbilities(caps.Contains("thinking"), caps.Contains("vision"), caps.Contains("tools"), context, levels);
            lock (AbilityCache) AbilityCache[model] = result;
            return result;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            var c = Catalog.ModelCatalog.Find(model);
            return new ModelAbilities(c?.Thinks == true, c?.Vision == true, c?.Tools == true, 0, []);
        }
    }

    static string? ErrorOf(string json)
    {
        try { return JsonNode.Parse(json)?["error"]?.GetValue<string>(); }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return json.Length is > 0 and < 300 ? json : null; }
    }

    /// <summary>Помилки Ollama — людською мовою.</summary>
    public static string Friendly(string error, string model)
    {
        string e = error.ToLowerInvariant();
        if (e.Contains("not found") && e.Contains("model")) return $"Модель «{model}» не встановлена. Завантаж її в розділі «Моделі».";
        if (e.Contains("does not support tools")) return $"Модель «{model}» не вміє користуватися інструментами — для агента обери іншу (з позначкою «Інструменти»).";
        if (e.Contains("does not support thinking")) return $"Модель «{model}» не вміє міркувати — вимкни «Міркування» в налаштуваннях.";
        if (e.Contains("does not support") && e.Contains("image")) return $"Модель «{model}» не бачить картинок. Обери модель з позначкою «Бачить картинки».";
        if (e.Contains("memory") || e.Contains("out of memory") || e.Contains("cuda error"))
            return "Моделі не вистачило пам'яті. Зменш «Пам'ять розмови» в налаштуваннях або обери меншу модель.";
        return "Ollama: " + error;
    }
}
