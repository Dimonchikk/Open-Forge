// Open Forge — текст з файлів для чату й «Знань»: звичайний текст і код, Word (.docx), PDF.
// Усе читається локально, без інтернету й без Microsoft Office.
using System.IO.Compression;
using System.Text;
using System.Xml;
using UglyToad.PdfPig;

namespace OpenForge.Core.Knowledge;

public static class TextExtractor
{
    /// <summary>Розширення, з яких уміємо брати текст.</summary>
    public static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".csv", ".tsv", ".json", ".xml", ".yaml", ".yml", ".ini", ".toml", ".log", ".html", ".htm",
        ".cs", ".py", ".js", ".ts", ".tsx", ".jsx", ".java", ".kt", ".c", ".h", ".cpp", ".hpp", ".go", ".rs", ".rb", ".php",
        ".swift", ".sql", ".sh", ".ps1", ".bat", ".css", ".scss", ".xaml", ".csproj", ".sln", ".lua", ".dart", ".vue", ".svelte",
    };

    public static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif" };

    public static bool CanRead(string path)
    {
        string ext = Path.GetExtension(path);
        return TextExtensions.Contains(ext) || ext.Equals(".docx", StringComparison.OrdinalIgnoreCase) || ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsImage(string path) => ImageExtensions.Contains(Path.GetExtension(path));

    /// <summary>Текст файлу (обрізаний до maxChars). null — формат не підтримується або файл не читається.</summary>
    public static string? Read(string path, int maxChars = 200_000)
    {
        try
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            string? text = ext switch
            {
                ".docx" => ReadDocx(path),
                ".pdf" => ReadPdf(path, maxChars),
                _ when TextExtensions.Contains(ext) => ReadPlain(path, maxChars),
                _ => null,
            };
            if (text == null) return null;
            return text.Length > maxChars ? text[..maxChars] + "\n…(далі обрізано)" : text;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or XmlException or InvalidOperationException
                                       or ArgumentException or NotSupportedException or IndexOutOfRangeException or NullReferenceException)
        {
            // PdfPig на пошкоджених файлах кидає різне — такий файл просто пропускаємо.
            return null;
        }
    }

    static string ReadPlain(string path, int maxChars)
    {
        using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[Math.Min(maxChars + 1, 4_000_000)];
        int read = reader.ReadBlock(buffer, 0, buffer.Length);
        string text = new(buffer, 0, read);
        // Двійковий файл з «текстовим» розширенням — не читаємо.
        return text.Contains('\0') ? "" : text;
    }

    static string ReadDocx(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry("word/document.xml") ?? throw new InvalidDataException("Це не документ Word.");
        using var stream = entry.Open();
        using var xml = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        var sb = new StringBuilder();
        while (xml.Read())
        {
            if (xml.NodeType != XmlNodeType.Element) continue;
            switch (xml.LocalName)
            {
                case "t": sb.Append(xml.ReadElementContentAsString()); break;
                case "tab": sb.Append('\t'); break;
                case "br": case "cr": sb.Append('\n'); break;
                case "p": if (sb.Length > 0) sb.Append('\n'); break;
            }
        }
        return sb.ToString().Trim();
    }

    static string ReadPdf(string path, int maxChars)
    {
        using var pdf = PdfDocument.Open(path);
        var sb = new StringBuilder();
        foreach (var page in pdf.GetPages())
        {
            sb.Append("[с. ").Append(page.Number).Append("]\n");
            sb.Append(UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor.ContentOrderTextExtractor.GetText(page)).Append("\n\n");
            if (sb.Length > maxChars) break;
        }
        return sb.ToString().Trim();
    }
}
