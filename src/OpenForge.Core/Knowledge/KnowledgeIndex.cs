// Open Forge — «Знання»: пошук по документах з підключених папок (PDF, Word, нотатки, код).
// Документи ріжуться на шматки по ~1200 символів, пошук — BM25 за словами (як у пошукових системах),
// без окремої моделі для векторів і без інтернету. Індекс лежить у папці даних (knowledge\index.json)
// і оновлюється лише для змінених файлів.
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OpenForge.Core.Storage;

namespace OpenForge.Core.Knowledge;

/// <summary>Знайдений уривок: з якого файлу, текст і наскільки підходить.</summary>
public sealed record KnowledgeHit(string File, string Text, double Score)
{
    public string Name => Path.GetFileName(File);
}

/// <summary>Підсумок по папці для сторінки «Знання».</summary>
public sealed record KnowledgeFolderInfo(string Folder, int Files, int Chunks, long Bytes, bool Exists);

/// <summary>Стан індексації: скільки файлів оброблено.</summary>
public sealed record IndexProgress(int Done, int Total, string File);

public static partial class KnowledgeIndex
{
    const int ChunkSize = 1200;
    const int Overlap = 150;
    const long MaxFileBytes = 60L << 20;

    sealed class FileEntry
    {
        public string Path { get; set; } = "";
        public string Folder { get; set; } = "";
        public long Size { get; set; }
        public DateTime Modified { get; set; }
        public List<string> Chunks { get; set; } = [];
    }

    static readonly object Sync = new();
    static List<FileEntry>? files;
    static Dictionary<string, int>? docFreq;
    static List<(FileEntry File, int Index, Dictionary<string, int> Terms, int Length)>? postings;
    static double avgLength;

    static string IndexFile => Path.Combine(AppPaths.Knowledge, "index.json");

    /// <summary>Чи є що шукати.</summary>
    public static bool HasDocuments
    {
        get
        {
            lock (Sync)
            {
                EnsureLoaded();
                return files!.Count > 0;
            }
        }
    }

    public static IReadOnlyList<KnowledgeFolderInfo> Folders()
    {
        lock (Sync)
        {
            EnsureLoaded();
            return SettingsStore.Current.KnowledgeFolders.Select(f =>
            {
                var inFolder = files!.Where(e => e.Folder.Equals(f, StringComparison.OrdinalIgnoreCase)).ToList();
                return new KnowledgeFolderInfo(f, inFolder.Count, inFolder.Sum(e => e.Chunks.Count), inFolder.Sum(e => e.Size), Directory.Exists(f));
            }).ToList();
        }
    }

    /// <summary>Файли в індексі (для списку на сторінці).</summary>
    public static IReadOnlyList<(string Path, int Chunks, long Size)> Files(string folder)
    {
        lock (Sync)
        {
            EnsureLoaded();
            return files!.Where(e => e.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase))
                .OrderBy(e => e.Path, StringComparer.OrdinalIgnoreCase)
                .Select(e => (e.Path, e.Chunks.Count, e.Size)).ToList();
        }
    }

    public static void AddFolder(string folder)
    {
        SettingsStore.Update(s =>
        {
            if (!s.KnowledgeFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)) s.KnowledgeFolders.Add(folder);
        });
    }

    public static void RemoveFolder(string folder)
    {
        SettingsStore.Update(s => s.KnowledgeFolders.RemoveAll(f => f.Equals(folder, StringComparison.OrdinalIgnoreCase)));
        lock (Sync)
        {
            EnsureLoaded();
            files!.RemoveAll(e => e.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase));
            Rebuild();
            SaveIndex();
        }
    }

    /// <summary>Оновити індекс: нові й змінені файли перечитати, зниклі — прибрати.</summary>
    public static async Task RefreshAsync(IProgress<IndexProgress>? progress, CancellationToken ct)
    {
        await Task.Run(() =>
        {
            List<FileEntry> current;
            lock (Sync)
            {
                EnsureLoaded();
                current = files!.ToList();
            }
            var known = current.ToDictionary(e => e.Path, StringComparer.OrdinalIgnoreCase);
            var result = new List<FileEntry>();
            var candidates = new List<(string Folder, FileInfo Info)>();
            foreach (string folder in SettingsStore.Current.KnowledgeFolders)
            {
                if (!Directory.Exists(folder)) continue;
                foreach (string path in SafeEnumerate(folder))
                {
                    if (!TextExtractor.CanRead(path)) continue;
                    var info = new FileInfo(path);
                    if (info.Length == 0 || info.Length > MaxFileBytes) continue;
                    candidates.Add((folder, info));
                }
            }

            int done = 0;
            foreach (var (folder, info) in candidates)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(new IndexProgress(done++, candidates.Count, info.Name));
                if (known.TryGetValue(info.FullName, out var old) && old.Size == info.Length && old.Modified == info.LastWriteTimeUtc)
                {
                    old.Folder = folder;
                    result.Add(old);
                    continue;
                }
                string? text = TextExtractor.Read(info.FullName, 3_000_000);
                if (string.IsNullOrWhiteSpace(text)) continue;
                result.Add(new FileEntry
                {
                    Path = info.FullName,
                    Folder = folder,
                    Size = info.Length,
                    Modified = info.LastWriteTimeUtc,
                    Chunks = Split(text),
                });
            }
            progress?.Report(new IndexProgress(candidates.Count, candidates.Count, ""));

            lock (Sync)
            {
                files = result;
                Rebuild();
                SaveIndex();
            }
        }, ct).ConfigureAwait(false);
    }

    static IEnumerable<string> SafeEnumerate(string root)
    {
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            string dir = stack.Pop();
            string[] subdirs, found;
            try
            {
                subdirs = Directory.GetDirectories(dir);
                found = Directory.GetFiles(dir);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            foreach (string s in subdirs)
            {
                string name = Path.GetFileName(s);
                // Службові й «важкі» папки пропускаємо.
                if (name.StartsWith('.') || name is "node_modules" or "bin" or "obj" or "__pycache__" or "venv" or ".venv") continue;
                stack.Push(s);
            }
            foreach (string f in found) yield return f;
        }
    }

    /// <summary>Шматки з перекриттям; ріжемо по абзацах, щоб не рвати речення.</summary>
    static List<string> Split(string text)
    {
        var chunks = new List<string>();
        text = text.Replace("\r\n", "\n");
        int start = 0;
        while (start < text.Length)
        {
            int end = Math.Min(text.Length, start + ChunkSize);
            if (end < text.Length)
            {
                int para = text.LastIndexOf("\n\n", end, Math.Min(end - start, ChunkSize / 2), StringComparison.Ordinal);
                int dot = text.LastIndexOf(". ", end, Math.Min(end - start, ChunkSize / 3), StringComparison.Ordinal);
                if (para > start + ChunkSize / 2) end = para;
                else if (dot > start + ChunkSize / 2) end = dot + 1;
            }
            string chunk = text[start..end].Trim();
            if (chunk.Length > 20) chunks.Add(chunk);
            if (end >= text.Length) break;
            start = Math.Max(end - Overlap, start + 1);
        }
        return chunks;
    }

    /// <summary>Найкращі уривки за запитом.</summary>
    public static List<KnowledgeHit> Search(string query, int count = 4)
    {
        lock (Sync)
        {
            EnsureLoaded();
            if (postings == null || postings.Count == 0) return [];
            var terms = Tokens(query).Distinct().ToList();
            if (terms.Count == 0) return [];
            int n = postings.Count;
            const double k1 = 1.4, b = 0.75;
            var scored = new List<(double Score, int Index)>();
            for (int i = 0; i < n; i++)
            {
                var p = postings[i];
                double score = 0;
                foreach (string t in terms)
                {
                    if (!p.Terms.TryGetValue(t, out int tf)) continue;
                    int df = docFreq!.GetValueOrDefault(t, 1);
                    double idf = Math.Log(1 + (n - df + 0.5) / (df + 0.5));
                    score += idf * tf * (k1 + 1) / (tf + k1 * (1 - b + b * p.Length / avgLength));
                }
                if (score > 0) scored.Add((score, i));
            }
            return scored.OrderByDescending(s => s.Score).Take(count)
                .Select(s => new KnowledgeHit(postings[s.Index].File.Path, postings[s.Index].File.Chunks[postings[s.Index].Index], s.Score))
                .ToList();
        }
    }

    /// <summary>Слова для пошуку: нижній регістр, без коротких, з грубим «стемінгом» (обрізаємо закінчення).</summary>
    static IEnumerable<string> Tokens(string text)
    {
        foreach (Match m in Word().Matches(text.ToLowerInvariant()))
        {
            string w = m.Value;
            if (w.Length < 3 || Stop.Contains(w)) continue;
            yield return w.Length > 6 ? w[..(w.Length - 2)] : w;
        }
    }

    static readonly HashSet<string> Stop = new(StringComparer.Ordinal)
    {
        "the", "and", "for", "with", "that", "this", "are", "was", "you", "not", "but", "from", "have",
        "що", "як", "так", "для", "або", "але", "це", "цей", "ця", "які", "який", "яка", "при", "без", "від", "над", "під",
        "чи", "щоб", "його", "її", "їх", "вже", "ще", "там", "тут", "мені", "мене", "тобі", "вони", "воно", "она", "это", "как",
    };

    static void EnsureLoaded()
    {
        if (files != null) return;
        files = [];
        try
        {
            if (File.Exists(IndexFile))
                files = JsonSerializer.Deserialize<List<FileEntry>>(File.ReadAllText(IndexFile, Encoding.UTF8)) ?? [];
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            files = [];
        }
        Rebuild();
    }

    static void Rebuild()
    {
        postings = [];
        docFreq = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var f in files!)
            for (int i = 0; i < f.Chunks.Count; i++)
            {
                var terms = new Dictionary<string, int>(StringComparer.Ordinal);
                int length = 0;
                foreach (string t in Tokens(f.Chunks[i] + " " + Path.GetFileNameWithoutExtension(f.Path)))
                {
                    terms[t] = terms.GetValueOrDefault(t) + 1;
                    length++;
                }
                foreach (string t in terms.Keys) docFreq[t] = docFreq.GetValueOrDefault(t) + 1;
                postings.Add((f, i, terms, Math.Max(1, length)));
            }
        avgLength = postings.Count == 0 ? 1 : postings.Average(p => p.Length);
    }

    static void SaveIndex()
    {
        try
        {
            string tmp = IndexFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(files), new UTF8Encoding(false));
            File.Move(tmp, IndexFile, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Не записалося — індекс збережеться наступного разу.
        }
    }

    /// <summary>Скинути (після перенесення папки даних).</summary>
    public static void Reset()
    {
        lock (Sync)
        {
            files = null;
            postings = null;
        }
    }

    [GeneratedRegex(@"[\p{L}\p{N}_]+")]
    private static partial Regex Word();
}
