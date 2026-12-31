// Open Forge — експорт чату: Markdown (.md), PDF (через Microsoft Edge, що є в кожній Windows) і Word (.docx).
// Markdown — як є; для PDF чат перетворюється на акуратну HTML-сторінку й друкується Edge без вікна;
// Word збирається напряму у форматі Office Open XML (заголовки, абзаци, списки, код моноширинним, таблиці текстом).
using System.Diagnostics;
using System.IO;
using System.IO.Packaging;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using OpenForge.Core.Chat;

namespace OpenForge.App.Services;

public static partial class ChatExport
{
    static string Who(StoredMessage m) => m.Role switch
    {
        "user" => "Ти",
        "summary" => "Стислий переказ попередньої розмови",
        _ => "Модель" + (string.IsNullOrEmpty(m.Model) ? "" : " · " + m.Model),
    };

    static IEnumerable<StoredMessage> Shown(Conversation c) => c.Messages.Where(m => m.Role is "user" or "assistant" or "summary");

    // ═════════════ Markdown ═════════════

    public static string ToMarkdown(Conversation c)
    {
        var sb = new StringBuilder();
        sb.Append("# ").AppendLine(c.Title).AppendLine();
        sb.Append("_Open Forge · ").Append(c.Updated.ToString("d MMMM yyyy, HH:mm", new System.Globalization.CultureInfo("uk-UA"))).AppendLine("_").AppendLine();
        foreach (var m in Shown(c))
        {
            sb.Append("## ").AppendLine(Who(m)).AppendLine();
            if (m.Files is { Count: > 0 })
                sb.Append("📎 ").AppendLine(string.Join(", ", m.Files.Select(f => f.Name))).AppendLine();
            if (m.Images is { Count: > 0 }) sb.Append("🖼 Фото: ").Append(m.Images.Count).AppendLine().AppendLine();
            sb.AppendLine(m.Content.Trim()).AppendLine();
        }
        return sb.ToString();
    }

    // ═════════════ HTML / PDF ═════════════

    public static string ToHtml(Conversation c)
    {
        var sb = new StringBuilder();
        sb.Append("<!doctype html><html lang=\"uk\"><head><meta charset=\"utf-8\"><title>").Append(WebUtility.HtmlEncode(c.Title)).Append("</title><style>")
          .Append("body{font-family:'Segoe UI',Inter,sans-serif;font-size:11pt;line-height:1.55;color:#1d1d1f;max-width:720px;margin:32px auto;padding:0 24px}")
          .Append("h1{font-size:20pt;margin:0 0 4px}.meta{color:#6e6e73;margin-bottom:24px}")
          .Append(".who{font-weight:600;font-size:10pt;color:#6e6e73;margin:22px 0 6px;text-transform:uppercase;letter-spacing:.04em}")
          .Append(".user{background:#eef4ff;border-radius:12px;padding:10px 14px}")
          .Append("pre{background:#f5f5f7;border-radius:8px;padding:10px 12px;white-space:pre-wrap;font-family:'Cascadia Mono',Consolas,monospace;font-size:9.5pt}")
          .Append("code{font-family:'Cascadia Mono',Consolas,monospace;background:#f5f5f7;border-radius:4px;padding:1px 4px}")
          .Append("pre code{background:none;padding:0}table{border-collapse:collapse}td,th{border:1px solid #ddd;padding:4px 8px}")
          .Append("blockquote{border-left:3px solid #ccc;margin:0;padding-left:12px;color:#555}")
          .Append("</style></head><body>");
        sb.Append("<h1>").Append(WebUtility.HtmlEncode(c.Title)).Append("</h1><div class=\"meta\">Open Forge · ")
          .Append(c.Updated.ToString("d MMMM yyyy, HH:mm", new System.Globalization.CultureInfo("uk-UA"))).Append("</div>");
        foreach (var m in Shown(c))
        {
            sb.Append("<div class=\"who\">").Append(WebUtility.HtmlEncode(Who(m))).Append("</div>");
            if (m.Files is { Count: > 0 })
                sb.Append("<p>📎 ").Append(WebUtility.HtmlEncode(string.Join(", ", m.Files.Select(f => f.Name)))).Append("</p>");
            if (m.Images != null)
                foreach (string img in m.Images)
                    sb.Append("<p><img style=\"max-width:100%;border-radius:8px\" src=\"data:image/png;base64,").Append(img).Append("\"></p>");
            sb.Append(m.Role == "user" ? "<div class=\"user\">" : "<div>").Append(MarkdownToHtml(m.Content)).Append("</div>");
        }
        sb.Append("</body></html>");
        return sb.ToString();
    }

    /// <summary>Простий перетворювач Markdown → HTML: заголовки, списки, код, цитати, таблиці, жирний, курсив, посилання.</summary>
    public static string MarkdownToHtml(string md)
    {
        var sb = new StringBuilder();
        var lines = md.Replace("\r\n", "\n").Split('\n');
        string? list = null;
        bool para = false;
        void CloseList() { if (list != null) { sb.Append("</").Append(list).Append('>'); list = null; } }
        void ClosePara() { if (para) { sb.Append("</p>"); para = false; } }

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.TrimStart().StartsWith("```"))
            {
                ClosePara(); CloseList();
                var code = new StringBuilder();
                for (i++; i < lines.Length && !lines[i].TrimStart().StartsWith("```"); i++) code.Append(lines[i]).Append('\n');
                sb.Append("<pre><code>").Append(WebUtility.HtmlEncode(code.ToString().TrimEnd())).Append("</code></pre>");
                continue;
            }
            if (line.Trim().Length == 0) { ClosePara(); CloseList(); continue; }
            var h = Heading().Match(line);
            if (h.Success)
            {
                ClosePara(); CloseList();
                int level = Math.Min(6, h.Groups[1].Length + 1);
                sb.Append("<h").Append(level).Append('>').Append(Inline(h.Groups[2].Value)).Append("</h").Append(level).Append('>');
                continue;
            }
            if (line.TrimStart().StartsWith('|') && i + 1 < lines.Length && TableRule().IsMatch(lines[i + 1]))
            {
                ClosePara(); CloseList();
                sb.Append("<table>");
                sb.Append("<tr>").Append(string.Concat(Cells(line).Select(c => "<th>" + Inline(c) + "</th>"))).Append("</tr>");
                for (i += 2; i < lines.Length && lines[i].TrimStart().StartsWith('|'); i++)
                    sb.Append("<tr>").Append(string.Concat(Cells(lines[i]).Select(c => "<td>" + Inline(c) + "</td>"))).Append("</tr>");
                i--;
                sb.Append("</table>");
                continue;
            }
            var bullet = Bullet().Match(line);
            var number = Numbered().Match(line);
            if (bullet.Success || number.Success)
            {
                ClosePara();
                string tag = bullet.Success ? "ul" : "ol";
                if (list != tag) { CloseList(); sb.Append('<').Append(tag).Append('>'); list = tag; }
                sb.Append("<li>").Append(Inline((bullet.Success ? bullet : number).Groups[1].Value)).Append("</li>");
                continue;
            }
            if (line.TrimStart().StartsWith('>'))
            {
                ClosePara(); CloseList();
                sb.Append("<blockquote>").Append(Inline(line.TrimStart().TrimStart('>').Trim())).Append("</blockquote>");
                continue;
            }
            if (line.Trim() is "---" or "***") { ClosePara(); CloseList(); sb.Append("<hr>"); continue; }
            CloseList();
            if (!para) { sb.Append("<p>"); para = true; }
            else sb.Append("<br>");
            sb.Append(Inline(line.Trim()));
        }
        ClosePara(); CloseList();
        return sb.ToString();
    }

    static IEnumerable<string> Cells(string row) => row.Trim().Trim('|').Split('|').Select(c => c.Trim());

    static string Inline(string text)
    {
        string s = WebUtility.HtmlEncode(text);
        s = InlineCode().Replace(s, "<code>$1</code>");
        s = Bold().Replace(s, "<b>$1</b>");
        s = Italic().Replace(s, "<i>$1</i>");
        s = Link().Replace(s, "<a href=\"$2\">$1</a>");
        return s;
    }

    /// <summary>Зберегти чат як PDF: HTML-сторінку друкує Microsoft Edge (чи Chrome) без вікна.</summary>
    public static async Task SavePdfAsync(Conversation c, string pdf)
    {
        string? browser = FindBrowser() ?? throw new IOException("Не знайдено Microsoft Edge чи Chrome, щоб зробити PDF. Збережи як Word або Markdown.");
        string html = Path.Combine(Path.GetTempPath(), "OpenForge-export-" + Guid.NewGuid().ToString("N") + ".html");
        await File.WriteAllTextAsync(html, ToHtml(c), new UTF8Encoding(true));
        string profile = Path.Combine(Path.GetTempPath(), "openforge_pdf_profile");
        var psi = new ProcessStartInfo(browser,
            $"--headless=new --disable-gpu --no-first-run --no-pdf-header-footer --user-data-dir=\"{profile}\" --print-to-pdf=\"{pdf}\" \"{new Uri(html).AbsoluteUri}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        try
        {
            if (File.Exists(pdf)) File.Delete(pdf);
            using var p = Process.Start(psi) ?? throw new IOException("Не вдалося запустити браузер для PDF.");
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            await p.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException) { throw new IOException("Браузер не встиг зробити PDF."); }
        finally
        {
            try { File.Delete(html); } catch (IOException) { }
        }
        if (!File.Exists(pdf)) throw new IOException("Браузер не створив PDF.");
    }

    static string? FindBrowser()
    {
        var dirs = new[]
        {
            Environment.GetEnvironmentVariable("ProgramFiles(x86)"), Environment.GetEnvironmentVariable("ProgramFiles"),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        };
        foreach (string rel in new[] { @"Microsoft\Edge\Application\msedge.exe", @"Google\Chrome\Application\chrome.exe" })
            foreach (string? d in dirs)
                if (!string.IsNullOrEmpty(d) && File.Exists(Path.Combine(d, rel))) return Path.Combine(d, rel);
        return null;
    }

    // ═════════════ Word (.docx) ═════════════

    const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    public static void SaveDocx(Conversation c, string file)
    {
        if (File.Exists(file)) File.Delete(file);
        using var package = Package.Open(file, FileMode.Create);
        var doc = package.CreatePart(new Uri("/word/document.xml", UriKind.Relative),
            "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml")!;
        package.CreateRelationship(doc.Uri, TargetMode.Internal,
            "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument");
        var styles = doc.Package.CreatePart(new Uri("/word/styles.xml", UriKind.Relative),
            "application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml")!;
        doc.CreateRelationship(new Uri("styles.xml", UriKind.Relative), TargetMode.Internal,
            "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles");

        using (var w = XmlWriter.Create(styles.GetStream(FileMode.Create), new XmlWriterSettings { Encoding = new UTF8Encoding(false) }))
        {
            w.WriteStartElement("w", "styles", W);
            w.WriteStartElement("w", "docDefaults", W);
            w.WriteStartElement("w", "rPrDefault", W);
            w.WriteStartElement("w", "rPr", W);
            Fonts(w, "Segoe UI");
            Val(w, "sz", "22");
            w.WriteEndElement(); w.WriteEndElement();
            w.WriteStartElement("w", "pPrDefault", W);
            w.WriteStartElement("w", "pPr", W);
            w.WriteStartElement("w", "spacing", W);
            w.WriteAttributeString("w", "after", W, "120");
            w.WriteAttributeString("w", "line", W, "276");
            w.WriteAttributeString("w", "lineRule", W, "auto");
            w.WriteEndElement();
            w.WriteEndElement(); w.WriteEndElement();
            w.WriteEndElement();
            w.WriteEndElement();
        }

        using (var w = XmlWriter.Create(doc.GetStream(FileMode.Create), new XmlWriterSettings { Encoding = new UTF8Encoding(false) }))
        {
            w.WriteStartElement("w", "document", W);
            w.WriteStartElement("w", "body", W);
            Para(w, c.Title, size: 36, bold: true);
            Para(w, "Open Forge · " + c.Updated.ToString("d MMMM yyyy, HH:mm", new System.Globalization.CultureInfo("uk-UA")), size: 18, color: "6E6E73");
            foreach (var m in Shown(c))
            {
                Para(w, Who(m).ToUpperInvariant(), size: 18, bold: true, color: m.Role == "user" ? "007AFF" : "6E6E73", before: 240);
                if (m.Files is { Count: > 0 }) Para(w, "📎 " + string.Join(", ", m.Files.Select(f => f.Name)), size: 20, color: "6E6E73");
                WriteMarkdown(w, m.Content);
            }
            w.WriteEndElement();
            w.WriteEndElement();
        }
    }

    static void WriteMarkdown(XmlWriter w, string md)
    {
        var lines = md.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.TrimStart().StartsWith("```"))
            {
                for (i++; i < lines.Length && !lines[i].TrimStart().StartsWith("```"); i++)
                    Para(w, lines[i].Length == 0 ? " " : lines[i], size: 19, mono: true, shade: true, after: 0);
                continue;
            }
            if (line.Trim().Length == 0) continue;
            var h = Heading().Match(line);
            if (h.Success) { Para(w, Plain(h.Groups[2].Value), size: h.Groups[1].Length <= 1 ? 30 : 26, bold: true, before: 160); continue; }
            var bullet = Bullet().Match(line);
            if (bullet.Success) { Para(w, "•  " + Plain(bullet.Groups[1].Value), indent: 360); continue; }
            var number = Numbered().Match(line);
            if (number.Success) { Para(w, line.Trim()[..(line.Trim().IndexOf(' ') + 1)] + Plain(number.Groups[1].Value), indent: 360); continue; }
            if (line.TrimStart().StartsWith('|'))
            {
                if (TableRule().IsMatch(line)) continue;
                Para(w, string.Join("   │   ", Cells(line).Select(Plain)), size: 20);
                continue;
            }
            Para(w, Plain(line.Trim().TrimStart('>').Trim()));
        }
    }

    static string Plain(string s)
    {
        s = InlineCode().Replace(s, "$1");
        s = Bold().Replace(s, "$1");
        s = Italic().Replace(s, "$1");
        s = Link().Replace(s, "$1 ($2)");
        return s;
    }

    static void Para(XmlWriter w, string text, int size = 22, bool bold = false, string? color = null, bool mono = false,
                     bool shade = false, int before = 0, int after = 120, int indent = 0)
    {
        w.WriteStartElement("w", "p", W);
        w.WriteStartElement("w", "pPr", W);
        w.WriteStartElement("w", "spacing", W);
        w.WriteAttributeString("w", "before", W, before.ToString());
        w.WriteAttributeString("w", "after", W, after.ToString());
        w.WriteEndElement();
        if (indent > 0)
        {
            w.WriteStartElement("w", "ind", W);
            w.WriteAttributeString("w", "left", W, indent.ToString());
            w.WriteEndElement();
        }
        if (shade)
        {
            w.WriteStartElement("w", "shd", W);
            w.WriteAttributeString("w", "val", W, "clear");
            w.WriteAttributeString("w", "color", W, "auto");
            w.WriteAttributeString("w", "fill", W, "F5F5F7");
            w.WriteEndElement();
        }
        w.WriteEndElement();
        w.WriteStartElement("w", "r", W);
        w.WriteStartElement("w", "rPr", W);
        if (mono) Fonts(w, "Consolas");
        if (bold) w.WriteElementString("w", "b", W, "");
        if (color != null) Val(w, "color", color);
        Val(w, "sz", size.ToString());
        w.WriteEndElement();
        w.WriteStartElement("w", "t", W);
        w.WriteAttributeString("xml", "space", null, "preserve");
        w.WriteString(Clean(text));
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
    }

    /// <summary>Прибрати символи, які XML не дозволяє.</summary>
    static string Clean(string s) => new(s.Where(XmlConvert.IsXmlChar).ToArray());

    static void Fonts(XmlWriter w, string font)
    {
        w.WriteStartElement("w", "rFonts", W);
        w.WriteAttributeString("w", "ascii", W, font);
        w.WriteAttributeString("w", "hAnsi", W, font);
        w.WriteAttributeString("w", "cs", W, font);
        w.WriteEndElement();
    }

    static void Val(XmlWriter w, string name, string value)
    {
        w.WriteStartElement("w", name, W);
        w.WriteAttributeString("w", "val", W, value);
        w.WriteEndElement();
    }

    [GeneratedRegex(@"^\s*(#{1,6})\s+(.*)$")] private static partial Regex Heading();
    [GeneratedRegex(@"^\s*\|?\s*:?-{3,}")] private static partial Regex TableRule();
    [GeneratedRegex(@"^\s*[-*+]\s+(.*)$")] private static partial Regex Bullet();
    [GeneratedRegex(@"^\s*\d+[.)]\s+(.*)$")] private static partial Regex Numbered();
    [GeneratedRegex(@"`([^`]+)`")] private static partial Regex InlineCode();
    [GeneratedRegex(@"\*\*(.+?)\*\*")] private static partial Regex Bold();
    [GeneratedRegex(@"(?<![*\w])\*(?!\s)(.+?)(?<!\s)\*(?![*\w])")] private static partial Regex Italic();
    [GeneratedRegex(@"\[([^\]]+)\]\((https?://[^)\s]+)\)")] private static partial Regex Link();
}
