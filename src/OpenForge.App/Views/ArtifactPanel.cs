// Open Forge — «Артефакт», як у Claude: сторінка HTML, картинка SVG чи код з відповіді відкриваються в панелі праворуч.
// Для HTML і SVG — вкладки «Перегляд» (вбудований браузер WebView2) і «Код»; для решти — лише код.
// Кнопки: копіювати, зберегти у файл, відкрити в браузері, закрити.
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using OpenForge.App.Controls;
using OpenForge.App.Services;
using OpenForge.Core.Storage;

namespace OpenForge.App.Views;

public sealed class ArtifactPanel : UserControl
{
    readonly TextBlock title, subtitle;
    readonly SegmentedControl tabs = new() { Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBox codeBox = new() { IsReadOnly = true };
    readonly Grid previewHost = new();
    readonly TextBlock previewMessage;
    readonly Button copy;
    WebView2? web;
    string lang = "", code = "";
    bool isPage;

    /// <summary>Чи живий перегляд сторінки готовий (для самоперевірки).</summary>
    public bool PreviewReady => web?.CoreWebView2 != null && web.Visibility == Visibility.Visible;

    /// <summary>Текст замість перегляду (помилка чи «Відкриваю…») — для самоперевірки.</summary>
    public string PreviewMessage => previewMessage.Text + (lastError != null ? " | " + lastError : "");
    string? lastError;

    /// <summary>Заголовок сторінки в перегляді (для самоперевірки).</summary>
    public async Task<string> PreviewTitleAsync() =>
        web?.CoreWebView2 == null ? "" : await web.CoreWebView2.ExecuteScriptAsync("document.title");

    /// <summary>Панель просить закритися.</summary>
    public event Action? CloseRequested;

    public ArtifactPanel()
    {
        title = Kit.Text("", "Text.Headline", wrap: false);
        subtitle = Kit.Text("", "Text.Caption", wrap: false);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(title);
        names.Children.Add(subtitle);

        tabs.Items.Add(new SegmentedItem { Content = "Перегляд" });
        tabs.Items.Add(new SegmentedItem { Content = "Код" });
        tabs.SelectedIndex = 0;
        tabs.SelectionChanged += (_, _) => ShowTab();

        copy = Kit.IconButton("Copy", "Копіювати код", () =>
        {
            try { Clipboard.SetText(code); copy!.ToolTip = "Скопійовано"; }
            catch (System.Runtime.InteropServices.COMException) { }
        });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(tabs);
        buttons.Children.Add(copy);
        buttons.Children.Add(Kit.IconButton("Download", "Зберегти у файл…", SaveAs));
        buttons.Children.Add(Kit.IconButton("ExternalLink", "Відкрити в браузері", OpenInBrowser));
        buttons.Children.Add(Kit.IconButton("X", "Закрити", () => CloseRequested?.Invoke()));

        var head = new DockPanel { Margin = new Thickness(16, 10, 10, 10) };
        DockPanel.SetDock(buttons, Dock.Right);
        head.Children.Add(buttons);
        var icon = new Icon { Kind = "FileCode", Size = 18, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(Icon.ForegroundProperty, "Brush.TextSecondary");
        DockPanel.SetDock(icon, Dock.Left);
        head.Children.Add(icon);
        head.Children.Add(names);

        codeBox.SetResourceReference(StyleProperty, "TextBox.Code");
        codeBox.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        codeBox.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        codeBox.Padding = new Thickness(16, 12, 16, 12);

        previewMessage = Kit.Text("", "Text.Secondary");
        previewMessage.Margin = new Thickness(24);
        previewMessage.HorizontalAlignment = HorizontalAlignment.Center;
        previewMessage.VerticalAlignment = VerticalAlignment.Center;
        previewMessage.TextAlignment = TextAlignment.Center;
        previewHost.Children.Add(previewMessage);

        var body = new Grid();
        body.Children.Add(previewHost);
        body.Children.Add(codeBox);

        var line = Kit.Divider();
        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(line, Dock.Top);
        root.Children.Add(head);
        root.Children.Add(line);
        root.Children.Add(body);

        var frame = new Border { Child = root, BorderThickness = new Thickness(1, 0, 0, 0) };
        frame.SetResourceReference(Border.BackgroundProperty, "Brush.CardBg");
        frame.SetResourceReference(Border.BorderBrushProperty, "Brush.Separator");
        Content = frame;
    }

    /// <summary>Чи можна показати це як сторінку (HTML / SVG).</summary>
    public static bool IsPage(string lang, string code)
    {
        string l = lang.Trim().ToLowerInvariant();
        return l is "html" or "htm" or "svg" ||
               (l.Length == 0 && code.TrimStart().StartsWith("<!doctype html", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Показати артефакт.</summary>
    public void Show(string language, string text)
    {
        lang = language.Trim().ToLowerInvariant();
        code = text;
        isPage = IsPage(lang, code);
        title.Text = isPage ? (lang == "svg" ? "Картинка SVG" : "Сторінка HTML") : "Код" + (lang.Length > 0 ? " · " + lang : "");
        int lines = code.Split('\n').Length;
        subtitle.Text = $"{lines} {(lines % 10 == 1 && lines % 100 != 11 ? "рядок" : lines % 10 is >= 2 and <= 4 && (lines % 100 < 12 || lines % 100 > 14) ? "рядки" : "рядків")}";
        codeBox.Text = code;
        tabs.Visibility = isPage ? Visibility.Visible : Visibility.Collapsed;
        tabs.SelectedIndex = isPage ? 0 : 1;
        ShowTab();
    }

    void ShowTab()
    {
        bool preview = isPage && tabs.SelectedIndex == 0;
        previewHost.Visibility = preview ? Visibility.Visible : Visibility.Collapsed;
        codeBox.Visibility = preview ? Visibility.Collapsed : Visibility.Visible;
        if (preview) _ = RenderAsync();
    }

    string PageHtml() => lang == "svg"
        ? "<!doctype html><html><head><meta charset=\"utf-8\"><style>html,body{margin:0;height:100%;display:flex;align-items:center;justify-content:center;background:#fff}svg{max-width:100%;max-height:100%}</style></head><body>" + code + "</body></html>"
        : code;

    async Task RenderAsync()
    {
        try
        {
            if (web == null)
            {
                previewMessage.Text = "Відкриваю перегляд…";
                var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(AppPaths.Data, "webview"));
                web = new WebView2();
                previewHost.Children.Add(web);
                await web.EnsureCoreWebView2Async(env);
                web.CoreWebView2.Settings.AreDevToolsEnabled = false;
                web.CoreWebView2.Settings.IsStatusBarEnabled = false;
                // Посилання зі сторінки відкриваються в звичайному браузері, а не в панелі.
                web.CoreWebView2.NewWindowRequested += (_, e) => { e.Handled = true; Launcher.Open(e.Uri); };
            }
            string html = PageHtml();
            if (Encoding.UTF8.GetByteCount(html) > 1_500_000)
            {
                web.Visibility = Visibility.Collapsed;
                previewMessage.Text = "Сторінка завелика для перегляду в панелі — відкрий її в браузері.";
                return;
            }
            web.Visibility = Visibility.Visible;
            web.NavigateToString(html);
        }
        catch (Exception e) when (e is WebView2RuntimeNotFoundException or System.Runtime.InteropServices.COMException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            lastError = e.GetType().Name + ": " + e.Message;
            if (web != null) web.Visibility = Visibility.Collapsed;
            previewMessage.Text = "Вбудований перегляд недоступний (немає Microsoft Edge WebView2). Відкрий сторінку в браузері кнопкою вгорі.";
        }
    }

    string TempFile()
    {
        string dir = Path.Combine(Path.GetTempPath(), "OpenForge-preview");
        Directory.CreateDirectory(dir);
        string ext = isPage ? (lang == "svg" ? "svg" : "html") : Extension(lang);
        string file = Path.Combine(dir, $"артефакт-{DateTime.Now:HHmmss}.{ext}");
        File.WriteAllText(file, code, new UTF8Encoding(true));
        return file;
    }

    void OpenInBrowser()
    {
        try { Launcher.Open(TempFile()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    void SaveAs()
    {
        string ext = isPage ? (lang == "svg" ? "svg" : "html") : Extension(lang);
        var dialog = new Microsoft.Win32.SaveFileDialog { FileName = "артефакт." + ext, Filter = $"*.{ext}|*.{ext}|Усі файли|*.*" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try { File.WriteAllText(dialog.FileName, code, new UTF8Encoding(false)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static string Extension(string lang) => lang switch
    {
        "python" or "py" => "py",
        "javascript" or "js" => "js",
        "typescript" or "ts" => "ts",
        "csharp" or "cs" or "c#" => "cs",
        "c++" or "cpp" => "cpp",
        "powershell" or "ps1" => "ps1",
        "bash" or "sh" or "shell" => "sh",
        "json" or "css" or "xml" or "sql" or "java" or "go" or "rs" or "c" or "md" or "yaml" or "yml" => lang,
        "markdown" => "md",
        "rust" => "rs",
        _ => "txt",
    };
}
