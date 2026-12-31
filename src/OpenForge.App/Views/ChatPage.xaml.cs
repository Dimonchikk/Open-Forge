// Open Forge — поведінка сторінки чату: Enter надсилає, Shift+Enter — новий рядок, «/» відкриває шаблони,
// Ctrl+V вставляє картинку, файли можна перетягнути; стрічка сама прокручується вниз, поки ти сам не відгорнеш угору.
using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OpenForge.App.Chat;
using OpenForge.App.Controls;
using OpenForge.Core.Chat;

namespace OpenForge.App.Views;

public partial class ChatPage : UserControl
{
    bool stickToBottom = true;

    public ChatPage()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is ChatViewModel old)
            {
                old.Messages.CollectionChanged -= OnMessagesChanged;
                old.PropertyChanged -= OnVmPropertyChanged;
            }
            if (e.NewValue is ChatViewModel vm)
            {
                vm.Messages.CollectionChanged += OnMessagesChanged;
                vm.PropertyChanged += OnVmPropertyChanged;
            }
            UpdateLayoutForEmpty();
        };
        IsVisibleChanged += async (_, e) =>
        {
            if (e.NewValue is not true || Vm is not { } vm) return;
            UpdateLayoutForEmpty();
            // Курсор — одразу, а не після оновлення моделей: воно триває кілька секунд, і меню, відкрите тим часом, закрилося б саме.
            _ = Dispatcher.BeginInvoke(() => InputBox.Focus(), System.Windows.Threading.DispatcherPriority.Input);
            await vm.RefreshModelsAsync();
        };
        Drop += OnDrop;
        DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
    }

    ChatViewModel? Vm => DataContext as ChatViewModel;

    /// <summary>Підключити вибір моделі, рівень «Думати» й показник пам'яті (їм потрібне все вікно, а не лише чат).</summary>
    public void Connect(Shell.ShellViewModel shell)
    {
        Meter.Usage = shell.Memory;
        Meter.Compact = shell.CompactCommand;
        var chat = shell.Chat;
        ModelButton.Choices = () => ModelChoices.For(shell, chat.Model, m => chat.Model = m);
        ThinkButton.Choices = () => chat.ThinkOptions.Select(o => new Choice(o.Label, o.Key switch
        {
            "off" => "Відповідає одразу",
            "auto" => "Модель вирішує сама",
            "on" or "high" => "Довше, але розумніше",
            "low" => "Трохи подумає",
            _ => "",
        }, chat.ThinkChoice?.Key == o.Key, () => chat.ThinkChoice = o)).ToList();
        void Labels()
        {
            ModelButton.Label = ModelChoices.NameOf(chat.Model);
            ThinkButton.Label = chat.ThinkChoice?.Label ?? "Думати";
        }
        chat.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ChatViewModel.Model) or nameof(ChatViewModel.ThinkChoice) or nameof(ChatViewModel.ModelThinks)) Labels();
        };
        Labels();
    }

    /// <summary>Привітання за часом доби — як у Claude на порожньому чаті.</summary>
    // Як у Claude: привітання за часом доби, іноді — «Знову до діла».
    static string Greeting(int hour)
    {
        string[] any = ["Знову до діла", "З поверненням", "Що робимо сьогодні"];
        string byTime = hour switch
        {
            >= 5 and < 12 => "Доброго ранку",
            >= 12 and < 18 => "Добрий день",
            >= 18 and < 23 => "Добрий вечір",
            _ => "Доброї ночі",
        };
        int pick = Random.Shared.Next(any.Length + 2);
        return pick < any.Length ? any[pick] : byTime;
    }

    void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ChatViewModel.IsEmpty) or nameof(ChatViewModel.ProjectName) or nameof(ChatViewModel.Temporary) or null or "") UpdateLayoutForEmpty();
    }

    /// <summary>Порожній чат — поле вводу посередині (нижній рядок забирає половину місця), інакше — внизу.</summary>
    void UpdateLayoutForEmpty()
    {
        bool empty = Vm?.IsEmpty ?? true;
        // Новий чат у проєкті — над полем назва проєкту (як у Claude), інакше — привітання за часом доби.
        GreetingText.Text = Vm?.Temporary == true ? "Тимчасовий чат"
            : Vm?.ProjectName ?? Greeting(DateTime.Now.Hour) + ", " + Shell.ShellViewModel.DisplayName();
        TemporaryHint.Visibility = Vm?.Temporary == true ? Visibility.Visible : Visibility.Collapsed;
        BottomRow.Height = empty ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Composer.MaxWidth = empty ? 680 : 760;
        Composer.Margin = empty ? new Thickness(24, 0, 24, 18) : new Thickness(24, 4, 24, 18);
        ProjectPickText.Text = Vm?.ProjectName ?? "Проєкт";

        // Порожній чат — модель і «Думати» під полем (як у Claude), у розмові — всередині поля.
        var target = empty ? (Panel)BelowRight : ToolsBar;
        foreach (var b in new FrameworkElement[] { ModelButton, ThinkButton })
        {
            if (ReferenceEquals(b.Parent, target)) continue;
            (b.Parent as Panel)?.Children.Remove(b);
        }
        if (empty)
        {
            if (ModelButton.Parent == null) BelowRight.Children.Add(ModelButton);
            if (ThinkButton.Parent == null) BelowRight.Children.Add(ThinkButton);
        }
        else
        {
            // Порядок праворуч у ToolsBar: надіслати, пам'ять, «Думати», модель.
            int at = ToolsBar.Children.IndexOf(Meter) + 1;
            if (ThinkButton.Parent == null) ToolsBar.Children.Insert(at, ThinkButton);
            if (ModelButton.Parent == null) ToolsBar.Children.Insert(at + 1, ModelButton);
        }
    }

    void OnProjectPick(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        var menu = new ContextMenu { PlacementTarget = ProjectPick, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var none = new MenuItem { Header = "Без проєкту" };
        none.Click += (_, _) => vm.NewChat();
        menu.Items.Add(none);
        var all = Core.Chat.ProjectStore.All();
        if (all.Count > 0) menu.Items.Add(new Separator());
        foreach (var p in all)
        {
            var m = new MenuItem { Header = p.Name };
            Ui.SetIcon(m, "FolderOpen");
            string id = p.Id;
            m.Click += (_, _) => vm.NewChatInProject(id);
            menu.Items.Add(m);
        }
        if (all.Count == 0)
        {
            var hint = new MenuItem { Header = "Проєктів ще немає — створи в «Проєктах»", IsEnabled = false };
            menu.Items.Add(hint);
        }
        menu.IsOpen = true;
    }

    /// <summary>Поставити курсор у поле вводу (після «Новий чат»).</summary>
    public void FocusInput() => Dispatcher.BeginInvoke(() =>
    {
        InputBox.Focus();
        InputBox.CaretIndex = InputBox.Text.Length;
    }, System.Windows.Threading.DispatcherPriority.Input);

    // ── Прокрутка ──

    void OnMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Нове повідомлення або відкрито інший чат — униз.
        stickToBottom = true;
        Dispatcher.BeginInvoke(() => Scroller.ScrollToEnd(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentHeightChange == 0)
        {
            // Прокрутив сам: якщо майже внизу — знову «прилипаємо».
            stickToBottom = Scroller.VerticalOffset >= Scroller.ScrollableHeight - 24;
        }
        else if (stickToBottom)
        {
            Scroller.ScrollToVerticalOffset(Scroller.ExtentHeight);
        }
    }

    // ── Поле вводу ──

    async void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        if (Vm is not { } vm) return;
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            if (vm.SendCommand.CanExecute(null)) await vm.SendCommand.ExecuteAsync(null);
            return;
        }
        if (e.Key == Key.Escape && vm.Busy)
        {
            e.Handled = true;
            vm.Stop();
            return;
        }
        if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (Clipboard.ContainsImage() && Clipboard.GetImage() is { } image)
            {
                e.Handled = true;
                vm.AddImage(image);
            }
            else if (Clipboard.ContainsFileDropList())
            {
                e.Handled = true;
                vm.AddFiles(Clipboard.GetFileDropList().Cast<string>());
            }
            return;
        }
    }

    /// <summary>«/» у порожньому полі — шаблони промтів (перевіряємо символ, тож працює в будь-якій розкладці).</summary>
    async void OnInputText(object sender, TextCompositionEventArgs e)
    {
        if (e.Text == "/" && InputBox.Text.Length == 0)
        {
            e.Handled = true;
            await ShowPromptsAsync();
        }
    }
    void OnPrompts(object sender, RoutedEventArgs e) => _ = ShowPromptsAsync();

    /// <summary>«+» у полі вводу: файли й фото, шаблони.</summary>
    void OnPlusMenu(object sender, RoutedEventArgs e)
    {
        if (PlusButton.ContextMenu is not { } menu) return;
        menu.DataContext = Vm;
        menu.PlacementTarget = PlusButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
        menu.IsOpen = true;
    }

    /// <summary>«Стиль» відповіді, як у Claude: набори для поточної моделі.</summary>
    void OnStyleMenu(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        var menu = new ContextMenu { PlacementTarget = StyleButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        foreach (var option in ChatViewModel.PresetOptions)
        {
            var item = new MenuItem { Header = option.Label, IsChecked = vm.PresetChoice?.Key == option.Key || vm.PresetChoice == null && option.Key == "default" };
            var o = option;
            item.Click += (_, _) => vm.PresetChoice = o;
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    async Task ShowPromptsAsync()
    {
        if (Vm is not { } vm || SheetHost.For(this) is not { } sheets) return;
        object? result = await sheets.Show(new PromptPickerSheet(Library.Prompts()), 560);
        if (result is PromptPickerSheet.NewTemplate)
        {
            await PromptsPage.EditTemplateAsync(this, null);
            await ShowPromptsAsync();
            return;
        }
        if (result is string text && text.Length > 0)
        {
            vm.InsertPrompt(text);
            FocusInput();
        }
    }

    void OnSuggestion(object sender, RoutedEventArgs e)
    {
        // Пігулка під полем (як у Claude) вставляє початок запиту з Tag, а курсор ставить у кінець — допиши сам.
        if (sender is Button b && (b.Tag as string ?? b.Content as string) is { } text && Vm is { } vm)
        {
            vm.Input = text;
            FocusInput();
        }
    }

    void OnDrop(object sender, DragEventArgs e)
    {
        if (Vm is { } vm && e.Data.GetData(DataFormats.FileDrop) is string[] files) vm.AddFiles(files);
    }

    // ── Джерела й навички ──

    void OnOpenSource(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string path } && File.Exists(path)) Launcher.Open(path);
    }

    async void OnEditProposal(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: Proposal p } || SheetHost.For(this) is not { } sheets || Vm is not { } vm) return;
        var sheet = new SkillSheet(p.Title, p.Description, p.Body);
        if (await sheets.Show(sheet, 620) is true)
        {
            p.Title = sheet.SkillName;
            p.Description = sheet.SkillDescription;
            p.Body = sheet.SkillBody;
            vm.AcceptProposalCommand.Execute(p);
        }
    }
}
