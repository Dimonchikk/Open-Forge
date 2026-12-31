// Open Forge — HTTP-клієнт Ollama (http://localhost:11434). Тут — базові запити: версія й встановлені моделі.
// Розмова (/api/chat), завантаження (/api/pull) та інше додаються в розділах чату й каталогу.
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenForge.Core.Ollama;

/// <summary>Встановлена модель зі списку /api/tags.</summary>
public sealed record InstalledModel(string Name, long Size, string? Family, string? ParameterSize, string? Quantization, DateTimeOffset? ModifiedAt);

public static class OllamaClient
{
    public const string DefaultHost = "http://localhost:11434";

    /// <summary>Адреса сервера: OLLAMA_HOST, якщо задана, інакше localhost:11434.</summary>
    public static string Host { get; } = ResolveHost();

    // Локальний сервер — без системного проксі (інакше бувають секундні затримки).
    public static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        BaseAddress = new Uri(Host),
        Timeout = Timeout.InfiniteTimeSpan,
    };

    static OllamaClient() =>
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("OpenForge/" + typeof(OllamaClient).Assembly.GetName().Version?.ToString(3));

    static string ResolveHost()
    {
        string? env = Environment.GetEnvironmentVariable("OLLAMA_HOST");
        if (string.IsNullOrWhiteSpace(env)) return DefaultHost;
        env = env.Trim();
        if (!env.Contains("://", StringComparison.Ordinal)) env = "http://" + env;
        // «0.0.0.0» — адреса для прослуховування, а підключатися треба до себе.
        env = env.Replace("://0.0.0.0", "://127.0.0.1", StringComparison.Ordinal);
        return Uri.TryCreate(env, UriKind.Absolute, out var uri)
            ? uri.GetLeftPart(UriPartial.Authority)
            : DefaultHost;
    }

    sealed record VersionReply([property: JsonPropertyName("version")] string? Version);

    sealed record TagsReply([property: JsonPropertyName("models")] List<TagModel>? Models);

    sealed record TagModel(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("model")] string? Model,
        [property: JsonPropertyName("size")] long Size,
        [property: JsonPropertyName("modified_at")] DateTimeOffset? ModifiedAt,
        [property: JsonPropertyName("details")] TagDetails? Details);

    sealed record TagDetails(
        [property: JsonPropertyName("family")] string? Family,
        [property: JsonPropertyName("parameter_size")] string? ParameterSize,
        [property: JsonPropertyName("quantization_level")] string? Quantization);

    /// <summary>Версія запущеної Ollama або null, якщо вона не відповідає.</summary>
    public static async Task<string?> VersionAsync(CancellationToken ct = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(2.5));
            var reply = await Http.GetFromJsonAsync<VersionReply>("/api/version", cts.Token).ConfigureAwait(false);
            return reply?.Version;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Встановлені моделі за абеткою. null — Ollama не відповіла.</summary>
    public static async Task<List<InstalledModel>?> ModelsAsync(CancellationToken ct = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            var reply = await Http.GetFromJsonAsync<TagsReply>("/api/tags", cts.Token).ConfigureAwait(false);
            return (reply?.Models ?? new List<TagModel>())
                .Select(m => new InstalledModel(m.Name ?? m.Model ?? "?", m.Size, m.Details?.Family, m.Details?.ParameterSize, m.Details?.Quantization, m.ModifiedAt))
                .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            return null;
        }
    }
}
