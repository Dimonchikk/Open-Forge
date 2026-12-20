// Open Forge — аркуш «Знайти моделі на дисках»: шукає на C:, D: та інших дисках папки Ollama з моделями
// (наприклад, поставлені командою «ollama pull» без програми) і файли .gguf. Знайдене можна одним натисканням
// перенести в папку Open Forge, .gguf — додати в Ollama, а Ollama — переналаштувати, щоб нові моделі йшли сюди.
using System.Windows;
using System.Windows.Controls;
using OpenForge.App.Controls;
using OpenForge.App.Services;
using OpenForge.App.Shell;
using OpenForge.Core.Ollama;
using OpenForge.Core.Storage;

namespace OpenForge.App.Views;

public sealed class FindModelsSheet : UserControl
{
    readonly ShellViewModel vm;
    readonly StackPanel results = new();
    readonly TextBlock status = Kit.Text("Шукаю на всіх дисках…", "Text.Secondary", wrap: false);
    readonly ProgressBar bar = new() { IsIndeterminate = true, Height = 4, Margin = new Thickness(0, 8, 0, 0) };
    readonly Button again, close;
    readonly CancellationTokenSource life = new();
    bool busy;

    /// <summary>Чи щось змінилось (тоді сторінка «Моделі» оновить список).</summary>
    public bool Changed { get; private set; }

    public FindModelsSheet(ShellViewModel vm)
    {
        this.vm = vm;
        var panel = new StackPanel();
        panel.Children.Add(Kit.Text("Знайти моделі на дисках", "Text.Title"));
        var intro = Kit.Text("Шукаю моделі Ollama й файли .gguf на всіх дисках (C:, D: …) — і ті, що ставились без Open Forge. " +
                             "Знайдене можна перенести в папку Open Forge, щоб усе було в одному місці.", "Text.Secondary");
        intro.Margin = new Thickness(0, 6, 0, 12);
        panel.Children.Add(intro);
        status.TextTrimming = TextTrimming.CharacterEllipsis;
        panel.Children.Add(status);
        panel.Children.Add(bar);
        results.Margin = new Thickness(0, 10, 0, 0);
        panel.Children.Add(new ScrollViewer { Content = results, MaxHeight = 440, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        again = Kit.Button("Шукати ще раз", "RefreshCw", click: () => _ = ScanAsync());
        again.Margin = new Thickness(0, 0, 8, 0);
        again.IsEnabled = false;
        close = Kit.Button("Готово", style: "Button.Primary", click: () =>
        {
            if (busy) return;   // переносимо чи додаємо модель — дочекатися (пошук же можна перервати)
            life.Cancel();
            SheetHost.For(this)?.Close(Changed);
        });
        close.IsCancel = true;
        buttons.Children.Add(again);
        buttons.Children.Add(close);
        panel.Children.Add(buttons);
        Content = panel;

        Loaded += (_, _) => _ = ScanAsync();
    }

    bool scanning;

    async Task ScanAsync()
    {
        if (busy || scanning) return;
        scanning = true;
        again.IsEnabled = false;
        results.Children.Clear();
        bar.IsIndeterminate = true;
        bar.Visibility = Visibility.Visible;
        status.Text = "Шукаю на всіх дисках…";
        var progress = new Progress<string>(dir => status.Text = "Переглядаю " + dir);
        try
        {
            var scan = await Task.Run(() => ModelFinder.Scan(progress, life.Token));
            Fill(scan);
        }
        catch (OperationCanceledException) { return; }
        finally
        {
            scanning = false;
            again.IsEnabled = true;
            bar.Visibility = Visibility.Collapsed;
        }
    }

    void Fill(ModelScan scan)
    {
        results.Children.Clear();
        var foreign = scan.Stores.Where(s => !s.IsOurs).ToList();
        int models = scan.Stores.Sum(s => s.Models.Count);
        status.Text = scan.Stores.Count == 0 && scan.Ggufs.Count == 0
            ? "Моделей на дисках не знайдено."
            : $"Знайдено: {Plural(models, "модель", "моделі", "моделей")} Ollama у {Plural(scan.Stores.Count, "папці", "папках", "папках")}" +
              (scan.Ggufs.Count > 0 ? $" і {Plural(scan.Ggufs.Count, "файл", "файли", "файлів")} .gguf" : "") + ".";

        // ── Папки Ollama ──
        if (scan.Stores.Count > 0)
        {
            results.Children.Add(Kit.Section("Папки з моделями Ollama", Tone.Accent, "Package"));
            var stack = new StackPanel();
            for (int i = 0; i < scan.Stores.Count; i++)
            {
                var s = scan.Stores[i];
                if (i > 0) stack.Children.Add(Kit.Divider());
                string names = string.Join(", ", s.Models.Take(6)) + (s.Models.Count > 6 ? $" і ще {s.Models.Count - 6}" : "");
                var tile = new ToneTile { Tone = s.IsOurs ? Tone.Success : Tone.Warning, Icon = s.IsOurs ? "Check" : "Folder", Size = 32 };
                var pills = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                if (s.IsOurs) pills.Children.Add(new Pill { Tone = Tone.Success, Text = "Папка Open Forge" });
                else if (s.IsOllamaTarget) pills.Children.Add(new Pill { Tone = Tone.Warning, Text = "Сюди зараз завантажує Ollama" });
                pills.Children.Add(Kit.IconButton("FolderOpen", "Відкрити папку", () => Launcher.Open(s.Folder)));
                stack.Children.Add(Kit.Row(s.Folder, $"{DataLocation.FormatSize(s.Bytes)} · {names}", tile, pills));
            }
            results.Children.Add(Kit.Card(stack));

            if (foreign.Count > 0)
            {
                long bytes = foreign.Sum(s => s.Bytes);
                var move = Kit.Button($"Перенести все в Open Forge ({DataLocation.FormatSize(bytes)})", "Folder", "Button.Primary", () => { });
                move.Click += async (_, _) => await AdoptAsync(move);
                move.Margin = new Thickness(0, 10, 0, 0);
                move.HorizontalAlignment = HorizontalAlignment.Left;
                results.Children.Add(move);
                var hint = Kit.Text($"Моделі переїдуть у {DataLocation.DataModels}, і Ollama надалі зберігатиме нові моделі теж туди. " +
                                    "На тому самому диску це миттєво, на інший — копіюється з прогресом.", "Text.Caption");
                hint.Margin = new Thickness(2, 6, 0, 0);
                results.Children.Add(hint);
            }
        }

        // ── Файли .gguf ──
        if (scan.Ggufs.Count > 0)
        {
            results.Children.Add(Kit.Section("Файли моделей .gguf", Tone.Purple, "Package"));
            var stack = new StackPanel();
            for (int i = 0; i < scan.Ggufs.Count; i++)
            {
                var g = scan.Ggufs[i];
                if (i > 0) stack.Children.Add(Kit.Divider());
                var tile = new ToneTile { Tone = Tone.Purple, Icon = "Package", Size = 32 };
                var add = Kit.Button("Додати в Ollama", "Plus", click: () => { });
                add.Click += async (_, _) => await ImportAsync(g, add);
                stack.Children.Add(Kit.Row(System.IO.Path.GetFileName(g.File), $"{DataLocation.FormatSize(g.Bytes)} · {g.File}", tile, add));
            }
            results.Children.Add(Kit.Card(stack));
        }

        // ── Куди завантажуватимуться нові моделі ──
        results.Children.Add(Kit.Section("Нові моделі", Tone.Success, "Download"));
        bool here = DataLocation.Same(DataLocation.OllamaModelsFolder, DataLocation.DataModels);
        var where = Kit.Text(here
            ? $"Нові моделі — і з Open Forge, і командою «ollama pull» — зберігаються в {DataLocation.DataModels}."
            : $"Зараз Ollama зберігає нові моделі в {DataLocation.OllamaModelsFolder}, а не в папці Open Forge ({DataLocation.DataModels}).",
            "Text.Body");
        var card = new StackPanel { Margin = new Thickness(16, 12, 16, 12) };
        card.Children.Add(where);
        if (!here)
        {
            var point = Kit.Button("Завантажувати в папку Open Forge", "Download", click: () => { });
            point.Click += async (_, _) => await PointHereAsync(point);
            point.Margin = new Thickness(0, 10, 0, 0);
            point.HorizontalAlignment = HorizontalAlignment.Left;
            card.Children.Add(point);
        }
        results.Children.Add(Kit.Card(card));
    }

    static string Plural(int n, string one, string few, string many)
    {
        int m10 = n % 10, m100 = n % 100;
        string word = m10 == 1 && m100 != 11 ? one : m10 is >= 2 and <= 4 && (m100 < 12 || m100 > 14) ? few : many;
        return n + " " + word;
    }

    /// <summary>Ollama тримає файли моделей — зупиняємо її на час перенесення (і значок у треї теж), потім запускаємо знову.</summary>
    async Task AdoptAsync(Button button)
    {
        if (busy) return;
        busy = true;
        button.IsEnabled = again.IsEnabled = close.IsEnabled = false;
        bool restart = vm.OllamaRunning || System.Diagnostics.Process.GetProcessesByName("ollama app").Length > 0;
        var progress = new Progress<MoveProgress>(p => button.Content = $"Переношу… {p.Percent:0} %");
        try
        {
            await vm.StopOllamaCommand.ExecuteAsync(null);
            await Task.Run(OllamaService.Stop);
            await Task.Run(() => DataLocation.AdoptOllamaModelsAsync(progress, CancellationToken.None));
            Changed = true;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            vm.Error = "Не вдалося перенести моделі: " + ex.Message;
        }
        finally
        {
            if (restart || Changed) await vm.StartOllamaCommand.ExecuteAsync(null);
            vm.RefreshStorage();
            busy = false;
            close.IsEnabled = true;
        }
        await ScanAsync();
    }

    async Task PointHereAsync(Button button)
    {
        if (busy) return;
        busy = true;
        button.IsEnabled = false;
        button.Content = "Перезапускаю Ollama…";
        try
        {
            DataLocation.PointOllamaHere();
            if (vm.OllamaRunning || System.Diagnostics.Process.GetProcessesByName("ollama app").Length > 0)
            {
                await vm.StopOllamaCommand.ExecuteAsync(null);
                await Task.Run(OllamaService.Stop);
                await vm.StartOllamaCommand.ExecuteAsync(null);
            }
            Changed = true;
        }
        finally { busy = false; }
        await ScanAsync();
    }

    async Task ImportAsync(FoundGguf g, Button button)
    {
        if (busy) return;
        if (!vm.OllamaRunning)
        {
            await vm.StartOllamaCommand.ExecuteAsync(null);
            if (!vm.OllamaRunning) { vm.Error = "Щоб додати модель, потрібна запущена Ollama."; return; }
        }
        busy = true;
        button.IsEnabled = close.IsEnabled = again.IsEnabled = false;
        var progress = new Progress<PullProgress>(p =>
            button.Content = p.Total > 0 ? $"{p.Status} {p.Completed * 100.0 / p.Total:0} %" : p.Status + "…");
        try
        {
            await Task.Run(() => ModelDownloader.ImportLocalGgufAsync(g.ModelName, g.File, progress, life.Token));
            button.Content = "Додано як " + g.ModelName;
            Changed = true;
            _ = vm.Chat.RefreshModelsAsync();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is FriendlyException or System.IO.IOException or System.Net.Http.HttpRequestException or UnauthorizedAccessException)
        {
            button.Content = "Додати в Ollama";
            button.IsEnabled = true;
            vm.Error = "Не вдалося додати «" + System.IO.Path.GetFileName(g.File) + "»: " + ex.Message;
        }
        finally
        {
            busy = false;
            close.IsEnabled = again.IsEnabled = true;
        }
    }
}
