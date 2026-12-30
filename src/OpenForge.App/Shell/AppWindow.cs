// Open Forge — базове вікно: заголовок зливається з верхньою смугою. Кнопки «Згорнути / Розгорнути / Закрити»
// малює CaptionButtons: рідні кнопки Windows суцільне тло вікна закриває, тож кожне вікно ставить свої.
// Перетягувати вікно можна за будь-яке порожнє місце смуги заголовка висотою CaptionHeight.
using System.Windows;
using System.Windows.Media;
using System.Windows.Shell;
using OpenForge.App.Theme;

namespace OpenForge.App.Shell;

public class AppWindow : Window
{
    /// <summary>Висота смуги заголовка / панелі інструментів.</summary>
    public const double CaptionHeight = 52;

    /// <summary>Скільки місця праворуч займають кнопки вікна (не класти туди свої кнопки).</summary>
    public const double CaptionButtonsWidth = 140;

    public AppWindow()
    {
        SetResourceReference(FontFamilyProperty, "Font.Sans");
        SetResourceReference(ForegroundProperty, "Brush.TextPrimary");
        FontSize = 14;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
        UseLayoutRounding = true;
        Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/OpenForge;component/Assets/app.ico"));

        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = CaptionHeight,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(-1),
            UseAeroCaptionButtons = false,
            CornerRadius = new CornerRadius(0),
        });
        Backdrop.Attach(this);
        StateChanged += (_, _) => FixMaximizedOverflow();
        Loaded += (_, _) => FixMaximizedOverflow();
    }

    // Розгорнуте вікно з WindowChrome виходить за екран на товщину рамки — компенсуємо відступом.
    void FixMaximizedOverflow()
    {
        if (Content is not FrameworkElement root) return;
        var b = SystemParameters.WindowResizeBorderThickness;
        double pad = SystemParameters.FixedFrameHorizontalBorderHeight;
        root.Margin = WindowState == WindowState.Maximized
            ? new Thickness(b.Left + pad, b.Top + pad, b.Right + pad, b.Bottom + pad)
            : new Thickness(0);
    }
}
