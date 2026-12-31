// Open Forge — завантаження й видалення моделей.
// 1) Звичайні моделі й посилання «hf.co/автор/репозиторій:варіант» — через Ollama (/api/pull): обрив не страшний,
//    повторне завантаження продовжує з того ж місця.
// 2) Файли .gguf з Hugging Face, які Ollama сама не бере (задовга назва репозиторію), — Open Forge завантажує файл сам
//    (з продовженням), рахує SHA-256, передає в Ollama (/api/blobs) і створює модель з короткою назвою (/api/create).
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using OpenForge.Core.Storage;

namespace OpenForge.Core.Ollama;

/// <summary>Стан завантаження для смужки прогресу.</summary>
public readonly record struct PullProgress(string Status, long Completed, long Total)
{
    public double Percent => Total <= 0 ? 0 : Math.Min(100, Completed * 100.0 / Total);
}

/// <summary>Помилка, яку можна показати користувачу як є.</summary>
public sealed class FriendlyException(string message) : Exception(message);

public static class ModelDownloader
{
    static readonly HttpClient Web = new(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    static ModelDownloader() => Web.DefaultRequestHeaders.UserAgent.ParseAdd("OpenForge");

    /// <summary>Завантажити модель через Ollama. Скасування безпечне: наступного разу Ollama докачає решту.</summary>
    public static async Task PullAsync(string model, IProgress<PullProgress> progress, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/pull")
        {
            Content = JsonContent.Create(new { model, stream = true }),
        };
        HttpResponseMessage response;
        try
        {
            response = await OllamaClient.Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            throw new FriendlyException("Ollama не запущена. Запусти її кнопкою вгорі й спробуй ще раз.");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
                throw new FriendlyException(Explain(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false), (int)response.StatusCode));

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var reader = new StreamReader(stream);
            var layers = new Dictionary<string, (long Total, long Done)>();
            while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
            {
                if (line.Length == 0) continue;
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.TryGetProperty("error", out var err)) throw new FriendlyException(Explain(err.GetString() ?? "", 0));

                string status = root.TryGetProperty("status", out var s) ? s.GetString() ?? "" : "";
                if (root.TryGetProperty("digest", out var dg) && root.TryGetProperty("total", out var tt) && tt.GetInt64() > 0)
                {
                    long done = root.TryGetProperty("completed", out var cc) ? cc.GetInt64() : 0;
                    layers[dg.GetString() ?? ""] = (tt.GetInt64(), done);
                }
                long total = layers.Values.Sum(l => l.Total), completed = layers.Values.Sum(l => l.Done);
                string label = status switch
                {
                    "success" => "Готово",
                    _ when status.StartsWith("pulling", StringComparison.Ordinal) => "Завантаження",
                    _ when status.StartsWith("verifying", StringComparison.Ordinal) => "Перевірка",
                    _ when status.StartsWith("writing", StringComparison.Ordinal) => "Запис",
                    _ => "Підготовка",
                };
                progress.Report(new PullProgress(label, completed, total));
                if (status == "success") return;
            }
        }
    }

    /// <summary>Видалити модель з диска.</summary>
    public static async Task DeleteAsync(string model, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, "/api/delete") { Content = JsonContent.Create(new { model }) };
        try
        {
            using var response = await OllamaClient.Http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new FriendlyException(Explain(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false), (int)response.StatusCode));
        }
        catch (HttpRequestException)
        {
            throw new FriendlyException("Ollama не запущена — видалити модель зараз не можна.");
        }
    }

    // ── Файли .gguf з Hugging Face ──

    /// <summary>Завантажити .gguf і додати в Ollama під назвою <paramref name="model"/>.</summary>
    public static async Task ImportGgufAsync(string model, string url, long bytes, IProgress<PullProgress> progress, CancellationToken ct)
    {
        string dir = Path.Combine(AppPaths.Data, "downloads");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, Path.GetFileName(new Uri(url).AbsolutePath));

        // Місце: решта файлу + копія в Ollama. Якщо це один диск — файл тимчасово займає місце двічі.
        long have = File.Exists(file) ? new FileInfo(file).Length : 0;
        long need = bytes - have + bytes + (512L << 20);
        long free = DataLocation.FreeSpace(dir);
        if (free >= 0 && free < need)
            throw new FriendlyException($"Замало місця: потрібно ≈ {DataLocation.FormatSize(need)}, вільно {DataLocation.FormatSize(free)}. " +
                                        "Файл тимчасово займає місце двічі, поки Ollama його не скопіює.");

        await DownloadAsync(url, file, bytes, progress, ct).ConfigureAwait(false);
        string digest = await Sha256Async(file, progress, ct).ConfigureAwait(false);
        await UploadAsync(file, digest, progress, ct).ConfigureAwait(false);

        progress.Report(new PullProgress("Створюю модель", 0, 0));
        await CreateAsync(model, Path.GetFileName(file), digest, ct).ConfigureAwait(false);
        try { File.Delete(file); }   // в Ollama тепер своя копія
        catch (IOException) { }
        progress.Report(new PullProgress("Готово", 1, 1));
    }

    /// <summary>Додати в Ollama файл .gguf, що вже лежить на диску (Ollama робить собі копію, сам файл лишається).</summary>
    public static async Task ImportLocalGgufAsync(string model, string file, IProgress<PullProgress> progress, CancellationToken ct)
    {
        string digest = await Sha256Async(file, progress, ct).ConfigureAwait(false);
        await UploadAsync(file, digest, progress, ct).ConfigureAwait(false);
        progress.Report(new PullProgress("Створюю модель", 0, 0));
        await CreateAsync(model, Path.GetFileName(file), digest, ct).ConfigureAwait(false);
        progress.Report(new PullProgress("Готово", 1, 1));
    }

    static async Task CreateAsync(string model, string fileName, string digest, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/create")
        {
            Content = JsonContent.Create(new Dictionary<string, object>
            {
                ["model"] = model,
                ["files"] = new Dictionary<string, string> { [fileName] = digest },
                ["stream"] = false,
            }),
        };
        using (var response = await OllamaClient.Http.SendAsync(request, ct).ConfigureAwait(false))
        {
            string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || text.Contains("\"error\"", StringComparison.Ordinal))
                throw new FriendlyException(Explain(text, (int)response.StatusCode));
        }
    }

    static async Task DownloadAsync(string url, string file, long bytes, IProgress<PullProgress> progress, CancellationToken ct)
    {
        long have = File.Exists(file) ? new FileInfo(file).Length : 0;
        if (have >= bytes) return;
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (have > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(have, null);
        using var response = await Web.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new FriendlyException($"Hugging Face відповів помилкою {(int)response.StatusCode}. Спробуй пізніше.");
        bool partial = response.StatusCode == HttpStatusCode.PartialContent;
        if (!partial) have = 0;

        await using var src = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var dst = new FileStream(file, partial ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20, true);
        var buffer = new byte[1 << 20];
        long done = have;
        var lastReport = DateTime.UtcNow;
        int read;
        while ((read = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            done += read;
            if ((DateTime.UtcNow - lastReport).TotalMilliseconds > 200)
            {
                progress.Report(new PullProgress("Завантаження з Hugging Face", done, bytes));
                lastReport = DateTime.UtcNow;
            }
        }
        await dst.FlushAsync(ct).ConfigureAwait(false);
        if (done != bytes)
            throw new FriendlyException($"Файл завантажився не повністю ({DataLocation.FormatSize(done)} з {DataLocation.FormatSize(bytes)}). " +
                                        "Натисни «Отримати» ще раз — докачається решта.");
    }

    static async Task<string> Sha256Async(string file, IProgress<PullProgress> progress, CancellationToken ct)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, true);
        var buffer = new byte[1 << 20];
        long done = 0;
        int read;
        while ((read = await fs.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            sha.AppendData(buffer, 0, read);
            done += read;
            progress.Report(new PullProgress("Перевірка файлу", done, fs.Length));
        }
        return "sha256:" + Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
    }

    static async Task UploadAsync(string file, string digest, IProgress<PullProgress> progress, CancellationToken ct)
    {
        using (var head = new HttpRequestMessage(HttpMethod.Head, "/api/blobs/" + digest))
        using (var exists = await OllamaClient.Http.SendAsync(head, ct).ConfigureAwait(false))
            if (exists.IsSuccessStatusCode) return;   // уже є (наприклад, після попередньої спроби)

        await using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, true);
        var content = new ProgressContent(fs, p => progress.Report(new PullProgress("Додаю в Ollama", p, fs.Length)));
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/blobs/" + digest) { Content = content };
        using var response = await OllamaClient.Http.SendAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new FriendlyException(Explain(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false), (int)response.StatusCode));
    }

    sealed class ProgressContent(Stream source, Action<long> report) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            var buffer = new byte[1 << 20];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            {
                await stream.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
                done += read;
                report(done);
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = source.Length;
            return true;
        }
    }

    // ── Помилки людською мовою ──

    static string Explain(string body, int code)
    {
        string text = body;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var e)) text = e.GetString() ?? body;
        }
        catch (JsonException) { }

        string lower = text.ToLowerInvariant();
        if (lower.Contains("file does not exist") || lower.Contains("not found") || lower.Contains("manifest unknown"))
            return "Такої моделі немає в Ollama. Перевір назву.";
        if (lower.Contains("no space") || lower.Contains("not enough space"))
            return "Замало місця на диску з моделями. Звільни місце або перенеси папку даних у «Налаштуваннях».";
        if (lower.Contains("timeout") || lower.Contains("timed out") || lower.Contains("connection"))
            return "Обірвався зв'язок з інтернетом. Натисни «Отримати» ще раз — завантаження продовжиться.";
        if (lower.Contains("unauthorized") || lower.Contains("401") || lower.Contains("403"))
            return "Ця модель закрита — потрібен доступ на Hugging Face.";
        return string.IsNullOrWhiteSpace(text) ? $"Ollama відповіла помилкою {code}." : text;
    }
}
