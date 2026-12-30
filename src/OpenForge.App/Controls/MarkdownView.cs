// Open Forge — відповідь моделі з розміткою Markdown: заголовки, списки, цитати, таблиці, **жирний**, *курсив*,
// `код`, посилання і блоки коду з кнопкою «Копіювати». Текст можна виділяти мишею й копіювати (RichTextBox лише для читання).
// Під час потокової відповіді незакритий блок коду показується як код до кінця тексту.
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace OpenForge.App.Controls;

public sealed partial class MarkdownView : RichTextBox
{
    public static readonly DependencyProperty MarkdownProperty = DependencyProperty.Register(
        nameof(Markdown), typeof(string), typeof(MarkdownView), new PropertyMetadata("", (d, _) => ((MarkdownView)d).Render()));

    public string Markdown { get => (string)GetValue(MarkdownProperty); set => SetValue(MarkdownProperty, value); }

    public MarkdownView()
    {
        IsReadOnly = true;
        IsDocumentEnabled = true;          // щоб кнопки й посилання всередині працювали
        BorderThickness = new Thickness(0);
        Background = Brushes.Transparent;
        Padding = new Thickness(0);
        Margin = new Thickness(-6, 0, 0, 0);   // у RichTextBox є внутрішній відступ — вирівнюємо з рештою тексту
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        FocusVisualStyle = null;
        Cursor = Cursors.IBeam;
        SetResourceReference(ForegroundProperty, "Brush.TextPrimary");
        SetResourceReference(SelectionBrushProperty, "Brush.Accent");
        SetResourceReference(FontFamilyProperty, "Font.Reading");
        FontSize = 15.5;
        AddHandler(Hyperlink.RequestNavigateEvent, new System.Windows.Navigation.RequestNavigateEventHandler((_, e) =>
        {
            if (e.Uri.Scheme is "http" or "https") Launcher.Open(e.Uri.AbsoluteUri);
            e.Handled = true;
        }));
        // Колесо миші — прокрутка всього чату, а не «застрягання» в повідомленні.
        PreviewMouseWheel += (_, e) =>
        {
            if (e.Handled) return;
            e.Handled = true;
            var forward = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = this };
            (Parent as UIElement ?? VisualTreeHelper.GetParent(this) as UIElement)?.RaiseEvent(forward);
        };
        Render();
    }

    void Render()
    {
        // Як у Claude: відповідь — шрифтом із засічками, трохи більшим і з повітряним інтервалом.
        var doc = new FlowDocument { PagePadding = new Thickness(0), LineHeight = 25, TextAlignment = TextAlignment.Left };
        doc.SetResourceReference(FlowDocument.ForegroundProperty, "Brush.TextPrimary");
        doc.SetResourceReference(FlowDocument.FontFamilyProperty, "Font.Reading");
        doc.FontSize = 15.5;
        foreach (var block in Parse(Markdown ?? "")) doc.Blocks.Add(block);
        Document = doc;
    }

    // ═════════════ Блоки ═════════════

    IEnumerable<Block> Parse(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var paragraph = new StringBuilder();
        List? list = null;
        bool ordered = false;

        IEnumerable<Block> FlushParagraph()
        {
            if (paragraph.Length > 0)
            {
                var p = new Paragraph { Margin = new Thickness(0, 0, 0, 10) };
                AddInlines(p.Inlines, paragraph.ToString().TrimEnd());
                paragraph.Clear();
                yield return p;
            }
        }

        IEnumerable<Block> FlushList()
        {
            if (list != null)
            {
                yield return list;
                list = null;
            }
        }

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            string trimmed = line.TrimStart();

            // Блок коду ```мова … ```
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                foreach (var b in FlushParagraph()) yield return b;
                foreach (var b in FlushList()) yield return b;
                string lang = trimmed[3..].Trim();
                var code = new StringBuilder();
                i++;
                while (i < lines.Length && !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    if (code.Length > 0) code.Append('\n');
                    code.Append(lines[i]);
                    i++;
                }
                yield return CodeBlock(lang, code.ToString());
                continue;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                foreach (var b in FlushParagraph()) yield return b;
                foreach (var b in FlushList()) yield return b;
                continue;
            }

            // Заголовки
            var heading = Heading().Match(line);
            if (heading.Success)
            {
                foreach (var b in FlushParagraph()) yield return b;
                foreach (var b in FlushList()) yield return b;
                int level = heading.Groups[1].Length;
                var h = new Paragraph
                {
                    FontWeight = FontWeights.SemiBold,
                    FontSize = level switch { 1 => 22, 2 => 19, 3 => 16.5, _ => 15.5 },
                    Margin = new Thickness(0, 8, 0, 6),
                };
                AddInlines(h.Inlines, heading.Groups[2].Value.Trim());
                yield return h;
                continue;
            }

            // Розділювач
            if (Rule().IsMatch(line))
            {
                foreach (var b in FlushParagraph()) yield return b;
                foreach (var b in FlushList()) yield return b;
                var rule = new Paragraph { Margin = new Thickness(0, 4, 0, 12), FontSize = 1, LineHeight = 1 };
                rule.SetResourceReference(Block.BorderBrushProperty, "Brush.Separator");
                rule.BorderThickness = new Thickness(0, 0, 0, 1);
                yield return rule;
                continue;
            }

            // Таблиця: рядки з «|», другий — роздільник «|---|»
            if (trimmed.StartsWith('|') && i + 1 < lines.Length && TableDivider().IsMatch(lines[i + 1]))
            {
                foreach (var b in FlushParagraph()) yield return b;
                foreach (var b in FlushList()) yield return b;
                var rows = new List<string> { line };
                i += 2;
                while (i < lines.Length && lines[i].TrimStart().StartsWith('|')) rows.Add(lines[i++]);
                i--;
                yield return Table(rows);
                continue;
            }

            // Цитата
            if (trimmed.StartsWith('>'))
            {
                foreach (var b in FlushParagraph()) yield return b;
                foreach (var b in FlushList()) yield return b;
                var quote = new Paragraph { Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(12, 2, 0, 2), BorderThickness = new Thickness(3, 0, 0, 0) };
                quote.SetResourceReference(Block.BorderBrushProperty, "Brush.Separator");
                quote.SetResourceReference(TextElement.ForegroundProperty, "Brush.TextSecondary");
                var quoteText = new StringBuilder(trimmed.TrimStart('>').TrimStart());
                while (i + 1 < lines.Length && lines[i + 1].TrimStart().StartsWith('>'))
                    quoteText.Append('\n').Append(lines[++i].TrimStart().TrimStart('>').TrimStart());
                AddInlines(quote.Inlines, quoteText.ToString());
                yield return quote;
                continue;
            }

            // Списки
            var bullet = Bullet().Match(line);
            var number = Numbered().Match(line);
            if (bullet.Success || number.Success)
            {
                foreach (var b in FlushParagraph()) yield return b;
                bool isOrdered = number.Success;
                if (list == null || ordered != isOrdered)
                {
                    foreach (var b in FlushList()) yield return b;
                    ordered = isOrdered;
                    list = new List
                    {
                        MarkerStyle = isOrdered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
                        Margin = new Thickness(0, 0, 0, 10),
                        Padding = new Thickness(22, 0, 0, 0),
                    };
                    if (isOrdered && int.TryParse(number.Groups[1].Value, out int startAt) && startAt > 1) list.StartIndex = startAt;
                }
                string itemText = isOrdered ? number.Groups[2].Value : bullet.Groups[2].Value;
                var item = new Paragraph { Margin = new Thickness(0, 0, 0, 3) };
                // Вкладений пункт — трохи правіше.
                int indent = (isOrdered ? number.Groups[0].Value : bullet.Groups[1].Value).TakeWhile(char.IsWhiteSpace).Count();
                if (indent >= 2) item.Margin = new Thickness(16, 0, 0, 3);
                AddInlines(item.Inlines, itemText);
                list.ListItems.Add(new ListItem(item));
                continue;
            }

            foreach (var b in FlushList()) yield return b;
            if (paragraph.Length > 0) paragraph.Append('\n');
            paragraph.Append(line);
        }
        foreach (var b in FlushParagraph()) yield return b;
        foreach (var b in FlushList()) yield return b;
    }

    /// <summary>Хтось (головне вікно) показує артефакти в панелі: мова блоку й код.</summary>
    public static event Action<string, string>? ArtifactRequested;

    Block CodeBlock(string lang, string code)
    {
        var copy = new Button
        {
            Content = "Копіювати",
            FontSize = 12,
            MinHeight = 24,
            Cursor = Cursors.Hand,
            Style = (Style)FindResource("Button.Ghost"),
        };
        Ui.SetIcon(copy, "Copy");
        Ui.SetIconSize(copy, 13);
        copy.SetResourceReference(ForegroundProperty, "Brush.TextSecondary");
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(code);
                copy.Content = "Скопійовано";
            }
            catch (System.Runtime.InteropServices.COMException) { copy.Content = "Буфер зайнятий — ще раз"; }
        };
        DockPanel.SetDock(copy, Dock.Right);
        var header = new DockPanel { Margin = new Thickness(12, 4, 6, 0) };
        header.Children.Add(copy);

        // Як у Claude: код, сторінку HTML чи картинку SVG можна відкрити артефактом у панелі праворуч
        // (для HTML і SVG там є живий перегляд). Якщо панелі немає — HTML/SVG відкриваються в браузері.
        bool page = Views.ArtifactPanel.IsPage(lang, code);
        if (page || ArtifactRequested != null)
        {
            var view = new Button
            {
                Content = page ? "Переглянути" : "Відкрити",
                FontSize = 12,
                MinHeight = 24,
                Cursor = Cursors.Hand,
                Style = (Style)FindResource("Button.Ghost"),
                ToolTip = page ? "Відкрити сторінку в панелі праворуч" : "Відкрити код у панелі праворуч",
            };
            Ui.SetIcon(view, page ? "Eye" : "PanelRight");
            Ui.SetIconSize(view, 13);
            view.SetResourceReference(ForegroundProperty, "Brush.TextSecondary");
            view.Click += (_, _) =>
            {
                if (ArtifactRequested != null) { ArtifactRequested(lang, code); return; }
                try
                {
                    string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "OpenForge-preview");
                    System.IO.Directory.CreateDirectory(dir);
                    string file = System.IO.Path.Combine(dir, $"сторінка-{DateTime.Now:HHmmss}.{(lang.Trim().ToLowerInvariant() == "svg" ? "svg" : "html")}");
                    System.IO.File.WriteAllText(file, code, new UTF8Encoding(true));
                    Launcher.Open(file);
                }
                catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { view.Content = "Не вдалося"; }
            };
            DockPanel.SetDock(view, Dock.Right);
            header.Children.Add(view);
        }
        header.Children.Add(new TextBlock
        {
            Text = lang.Length > 0 ? lang : "код",
            Style = (Style)FindResource("Text.Caption"),
            VerticalAlignment = VerticalAlignment.Center,
        });

        // Код — у полі лише для читання: виділяється й копіюється частинами, довгі рядки прокручуються вбік.
        var body = new TextBox
        {
            Text = code,
            IsReadOnly = true,
            Style = (Style)FindResource("TextBox.Code"),
        };

        var panel = new StackPanel();
        panel.Children.Add(header);
        panel.Children.Add(body);
        var border = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Child = panel, Cursor = Cursors.Arrow };
        border.SetResourceReference(Border.BackgroundProperty, "Brush.CodeBg");
        border.SetResourceReference(Border.BorderBrushProperty, "Brush.Separator");
        return new BlockUIContainer(border) { Margin = new Thickness(0, 2, 0, 12) };
    }

    Block Table(List<string> rows)
    {
        static List<string> Cells(string row) => row.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToList();
        var header = Cells(rows[0]);
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 0, 0, 12), BorderThickness = new Thickness(1) };
        table.SetResourceReference(Block.BorderBrushProperty, "Brush.Separator");
        foreach (var _ in header) table.Columns.Add(new TableColumn());
        var group = new TableRowGroup();
        for (int r = 0; r < rows.Count; r++)
        {
            var cells = Cells(rows[r]);
            var row = new TableRow();
            if (r == 0) row.SetResourceReference(TableRow.BackgroundProperty, "Brush.CodeBg");
            for (int c = 0; c < header.Count; c++)
            {
                var p = new Paragraph { Margin = new Thickness(0) };
                if (r == 0) p.FontWeight = FontWeights.SemiBold;
                AddInlines(p.Inlines, c < cells.Count ? cells[c] : "");
                var cell = new TableCell(p) { Padding = new Thickness(8, 4, 8, 4), BorderThickness = new Thickness(0, 0, 1, 1) };
                cell.SetResourceReference(TableCell.BorderBrushProperty, "Brush.Separator");
                row.Cells.Add(cell);
            }
            group.Rows.Add(row);
        }
        table.RowGroups.Add(group);
        return table;
    }

    // ═════════════ Рядок: **жирний**, *курсив*, `код`, [посилання](url) ═════════════

    void AddInlines(InlineCollection target, string text)
    {
        int pos = 0;
        foreach (Match m in InlineToken().Matches(text))
        {
            if (m.Index > pos) AddPlain(target, text[pos..m.Index]);
            if (m.Groups["code"].Success)
            {
                var run = new Run(m.Groups["code"].Value) { FontSize = 13 };
                run.SetResourceReference(TextElement.FontFamilyProperty, "Font.Mono");
                run.SetResourceReference(TextElement.BackgroundProperty, "Brush.CodeBg");
                run.SetResourceReference(TextElement.ForegroundProperty, "Brush.TextOnAccentSoft");
                target.Add(run);
            }
            else if (m.Groups["bold"].Success)
            {
                var bold = new Bold();
                AddInlines(bold.Inlines, m.Groups["bold"].Value);
                target.Add(bold);
            }
            else if (m.Groups["italic"].Success)
            {
                var italic = new Italic();
                AddInlines(italic.Inlines, m.Groups["italic"].Value);
                target.Add(italic);
            }
            else if (m.Groups["text"].Success && Uri.TryCreate(m.Groups["url"].Value, UriKind.Absolute, out var uri))
            {
                var link = new Hyperlink(new Run(m.Groups["text"].Value)) { NavigateUri = uri, ToolTip = uri.AbsoluteUri, Cursor = Cursors.Hand };
                link.SetResourceReference(TextElement.ForegroundProperty, "Brush.Accent");
                target.Add(link);
            }
            else AddPlain(target, m.Value);
            pos = m.Index + m.Length;
        }
        if (pos < text.Length) AddPlain(target, text[pos..]);
    }

    static void AddPlain(InlineCollection target, string text)
    {
        var parts = text.Split('\n');
        for (int i = 0; i < parts.Length; i++)
        {
            if (i > 0) target.Add(new LineBreak());
            if (parts[i].Length > 0) target.Add(new Run(parts[i]));
        }
    }

    [GeneratedRegex(@"^\s{0,3}(#{1,6})\s+(.*)$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^\s{0,3}([-*_])(\s*\1){2,}\s*$")]
    private static partial Regex Rule();

    [GeneratedRegex(@"^\s*\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)*\|?\s*$")]
    private static partial Regex TableDivider();

    [GeneratedRegex(@"^(\s*[-*+•])\s+(.*)$")]
    private static partial Regex Bullet();

    [GeneratedRegex(@"^\s*(\d{1,3})[.)]\s+(.*)$")]
    private static partial Regex Numbered();

    [GeneratedRegex(@"`(?<code>[^`\n]+)`|\*\*(?<bold>[^*\n]+?)\*\*|__(?<bold>[^_\n]+?)__|(?<![\w*])\*(?<italic>[^*\n]+?)\*(?![\w*])|\[(?<text>[^\]\n]+)\]\((?<url>[^)\s]+)\)")]
    private static partial Regex InlineToken();
}
