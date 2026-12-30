// Open Forge — показник пам'яті розмови в полі вводу: маленька смужка, що заповнюється (жовтіє від 60 %, червоніє
// від 85 %). Натискаєш — картка: скільки зайнято, на що саме, скільки вільно, і кнопка «Стиснути розмову».
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using OpenForge.App.Shell;

namespace OpenForge.App.Controls;

public sealed class MemoryMeter : Button
{
    const double BarWidth = 26;

    readonly Border fill = new() { HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(3), Height = 6 };
    readonly Popup popup = new() { AllowsTransparency = true, StaysOpen = false, Placement = PlacementMode.Custom, PopupAnimation = PopupAnimation.Fade };
    DateTime closedAt;

    public static readonly DependencyProperty UsageProperty = DependencyProperty.Register(
        nameof(Usage), typeof(ContextUsage), typeof(MemoryMeter), new PropertyMetadata(null, (d, e) => ((MemoryMeter)d).OnUsage(e.OldValue as ContextUsage, e.NewValue as ContextUsage)));

    /// <summary>Команда «Стиснути розмову» (немає — кнопки в картці теж немає).</summary>
    public static readonly DependencyProperty CompactProperty = DependencyProperty.Register(
        nameof(Compact), typeof(ICommand), typeof(MemoryMeter));

    public ContextUsage? Usage { get => (ContextUsage?)GetValue(UsageProperty); set => SetValue(UsageProperty, value); }
    public ICommand? Compact { get => (ICommand?)GetValue(CompactProperty); set => SetValue(CompactProperty, value); }

    public MemoryMeter()
    {
        SetResourceReference(StyleProperty, "Button.Ghost");
        Padding = new Thickness(8, 0, 8, 0);
        MinHeight = 30;
        VerticalAlignment = VerticalAlignment.Center;
        var track = new Border { Width = BarWidth, Height = 6, CornerRadius = new CornerRadius(3), Child = fill, VerticalAlignment = VerticalAlignment.Center };
        track.SetResourceReference(Border.BackgroundProperty, "Brush.ToggleOff");
        Content = track;
        popup.PlacementTarget = this;
        // Над кнопкою, правим краєм до неї: справа вже край вікна.
        popup.CustomPopupPlacementCallback = (size, target, _) =>
            [new CustomPopupPlacement(new Point(target.Width - size.Width + 14, 8 - size.Height), PopupPrimaryAxis.Vertical)];
        popup.Closed += (_, _) => closedAt = DateTime.Now;
        Click += (_, _) =>
        {
            // Клік по кнопці, поки картка відкрита, вже закрив її — не відкривати знову.
            if (DateTime.Now - closedAt > TimeSpan.FromMilliseconds(250)) OpenCard();
        };
        Update();
    }

    void OnUsage(ContextUsage? old, ContextUsage? now)
    {
        if (old != null) old.PropertyChanged -= OnChanged;
        if (now != null) now.PropertyChanged += OnChanged;
        Update();
    }

    void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        Update();
        if (popup.IsOpen) popup.Child = Card();
    }

    void Update()
    {
        double p = Usage?.Percent ?? 0;
        fill.Width = p <= 0 ? 0 : Math.Max(4, BarWidth * p / 100);
        fill.SetResourceReference(Border.BackgroundProperty, p >= 85 ? "Brush.Danger" : p >= 60 ? "Brush.Warning" : "Brush.TextSecondary");
        ToolTip = $"Пам'ять розмови: зайнято {p:0} %";
        System.Windows.Automation.AutomationProperties.SetName(this, (string)ToolTip);
    }

    public void OpenCard()
    {
        popup.Child = Card();
        popup.IsOpen = true;
    }

    public void CloseCard() => popup.IsOpen = false;

    /// <summary>Для самоперевірки: де картка відносно вікна.</summary>
    public Rect CardBoundsForTest(Window w)
    {
        if (popup.Child is not FrameworkElement c || PresentationSource.FromVisual(c) == null) return Rect.Empty;
        return new Rect(w.PointFromScreen(c.PointToScreen(new Point(0, 0))), new Size(c.ActualWidth, c.ActualHeight));
    }

    /// <summary>Для самоперевірки: увесь текст картки.</summary>
    public string CardTextForTest()
    {
        var parts = new List<string>();
        void Walk(DependencyObject o)
        {
            if (o is TextBlock t) parts.Add(t.Text);
            foreach (var c in LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>()) Walk(c);
        }
        if (popup.Child != null) Walk(popup.Child);
        return string.Join(" | ", parts);
    }

    static TextBlock Text(string text, double size, string brush, FontWeight? weight = null)
    {
        var t = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Sans");
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    UIElement Card()
    {
        var u = Usage ?? new ContextUsage();
        var body = new StackPanel { Width = 270 };

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var amount = Text(u.UsedText, 12, "Brush.TextSecondary");
        DockPanel.SetDock(amount, Dock.Right);
        head.Children.Add(amount);
        head.Children.Add(Text($"Зайнято {u.Percent:0} %", 14, "Brush.TextPrimary", FontWeights.SemiBold));
        body.Children.Add(head);

        // Смуга з частинами: кожна — своїм кольором, решта — вільне місце.
        var bar = new Grid { Height = 8 };
        var parts = u.Parts.Where(p => p.Tokens > 0).ToList();
        foreach (var p in parts) bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(p.Tokens, GridUnitType.Star) });
        int free = Math.Max(0, u.Limit - u.Used);
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(free, 1), GridUnitType.Star) });
        for (int i = 0; i < parts.Count; i++)
        {
            var seg = new Border { MinWidth = 2 };
            seg.SetResourceReference(Border.BackgroundProperty, "Brush." + parts[i].BrushKey);
            Grid.SetColumn(seg, i);
            bar.Children.Add(seg);
        }
        var frame = new Border { CornerRadius = new CornerRadius(3), Child = bar, Margin = new Thickness(0, 0, 0, 10) };
        frame.SetResourceReference(Border.BackgroundProperty, "Brush.TrackBg");
        body.Children.Add(frame);

        void Row(string name, int tokens, string brush)
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var dot = new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
            dot.SetResourceReference(Border.BackgroundProperty, brush);
            DockPanel.SetDock(dot, Dock.Left);
            row.Children.Add(dot);
            var percent = Text($"{(u.Limit > 0 ? tokens * 100.0 / u.Limit : 0):0} %", 12.5, "Brush.TextPrimary", FontWeights.Medium);
            percent.Width = 42;
            percent.TextAlignment = TextAlignment.Right;
            DockPanel.SetDock(percent, Dock.Right);
            row.Children.Add(percent);
            var count = Text(ContextUsage.Format(tokens), 12.5, "Brush.TextSecondary");
            DockPanel.SetDock(count, Dock.Right);
            row.Children.Add(count);
            row.Children.Add(Text(name, 12.5, "Brush.TextPrimary"));
            body.Children.Add(row);
        }
        foreach (var p in u.Parts.Where(p => p.Tokens > 0)) Row(p.Name, p.Tokens, "Brush." + p.BrushKey);
        Row("Вільне місце", free, "Brush.ToggleOff");

        var hint = Text(u.Hint, 12, "Brush.TextSecondary");
        hint.TextWrapping = TextWrapping.Wrap;
        hint.Margin = new Thickness(0, 8, 0, 0);
        body.Children.Add(hint);

        if (Compact is { } command)
        {
            var b = new Button { Content = "Стиснути розмову", HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 12, 0, 0), IsEnabled = command.CanExecute(null) };
            b.SetResourceReference(StyleProperty, "Button.Secondary");
            b.ToolTip = "Модель коротко перекаже старі повідомлення: місце звільниться, а суть залишиться";
            b.Click += (_, _) =>
            {
                popup.IsOpen = false;
                if (command.CanExecute(null)) command.Execute(null);
            };
            body.Children.Add(b);
        }

        var card = new Border { Child = body, CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 14, 16, 14), BorderThickness = new Thickness(1), Margin = new Thickness(14, 6, 14, 20) };
        card.SetResourceReference(Border.BackgroundProperty, "Brush.ElevatedBg");
        card.SetResourceReference(Border.BorderBrushProperty, "Brush.CardStroke");
        card.SetResourceReference(EffectProperty, "Effect.Popup");
        return card;
    }
}
