// Open Forge — оновлення програми з GitHub Releases: перевірити, чи вийшла новіша версія,
// завантажити її інсталятор з прогресом і запустити (інсталятор сам закриє цю копію й оновить програму,
// а моделі, чати й налаштування залишаються на місці).
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace OpenForge.App.Services;

public sealed record UpdateInfo(string Version, string PageUrl, string? SetupUrl, long SetupBytes, string Notes);

public static class Updates
{
    const string Api = "https://api.github.com/repos/Dimonchikk/Open-Forge/releases/latest";
    public const string ReleasesPage = "https://github.com/Dimonchikk/Open-Forge/releases/latest";

    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("OpenForge/" + Setup.Version);
        return c;
    }

    static Version Parse(string v)
    {
        string s = v.Trim().TrimStart('v', 'V');
        int dash = s.IndexOfAny(['-', '+', ' ']);
        if (dash > 0) s = s[..dash];
        if (!s.Contains('.')) s += ".0";
        return System.Version.TryParse(s, out var r) ? r : new Version(0, 0);
    }

    /// <summary>Чи новіша версія a за b («2.17» &gt; «2.16», «2.16.1» &gt; «2.16»).</summary>
    public static bool IsNewer(string a, string b)
    {
        Version x = Parse(a), y = Parse(b);
        static Version Norm(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
        return Norm(x) > Norm(y);
    }

    /// <summary>Остання опублікована версія, або null, якщо немає інтернету чи GitHub не відповів.</summary>
    public static async Task<UpdateInfo?> LatestAsync(CancellationToken ct = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(15));
            string json = await Http.GetStringAsync(Api, cts.Token).ConfigureAwait(false);
            if (JsonNode.Parse(json) is not JsonObject o) return null;
            string tag = o["tag_name"]?.GetValue<string>() ?? "";
            if (tag.Length == 0) return null;
            string? url = null;
            long bytes = 0;
            if (o["assets"] is JsonArray assets)
                foreach (var a in assets)
                    if (a?["name"]?.GetValue<string>() is "OpenForge-setup.exe" or "OpenForge.exe" && url == null)
                    {
                        url = a["browser_download_url"]?.GetValue<string>();
                        bytes = a["size"]?.GetValue<long>() ?? 0;
                    }
            return new UpdateInfo(tag.TrimStart('v', 'V'), o["html_url"]?.GetValue<string>() ?? ReleasesPage, url, bytes,
                                  o["body"]?.GetValue<string>() ?? "");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Нова версія, якщо вона є (інакше null).</summary>
    public static async Task<UpdateInfo?> AvailableAsync(CancellationToken ct = default)
    {
        var latest = await LatestAsync(ct).ConfigureAwait(false);
        return latest != null && IsNewer(latest.Version, Setup.Version) ? latest : null;
    }

    /// <summary>Завантажити інсталятор нової версії й запустити його. Після цього програму треба закрити.</summary>
    public static async Task DownloadAndRunAsync(UpdateInfo info, IProgress<double> progress, CancellationToken ct)
    {
        if (info.SetupUrl == null) throw new IOException("У релізі немає файлу інсталятора.");
        string file = Path.Combine(Path.GetTempPath(), $"OpenForge-setup-{info.Version}.exe");
        string part = file + ".part";
        using (var response = await Http.GetAsync(info.SetupUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();
            long total = response.Content.Headers.ContentLength ?? info.SetupBytes;
            await using var src = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using (var dst = File.Create(part))
            {
                var buffer = new byte[1 << 16];
                long done = 0;
                int n;
                while ((n = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                    done += n;
                    if (total > 0) progress.Report(done * 100.0 / total);
                }
            }
        }
        File.Move(part, file, overwrite: true);
        Process.Start(new ProcessStartInfo(file) { UseShellExecute = true })?.Dispose();
    }
}
