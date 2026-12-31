// Open Forge — палітра Open Forge (теплий папір, графіт і вогняний акцент Іскрика) для світлої й темної теми.
// Кожен колір стає ресурсом «Brush.<Назва>» (SolidColorBrush) і «Color.<Назва>»; у XAML — {DynamicResource Brush.Accent}.
using System.Windows.Media;

namespace OpenForge.App.Theme;

public static class Palette
{
    /// <summary>Пара кольорів: для світлої й для темної теми.</summary>
    public readonly record struct Pair(Color Light, Color Dark);

    static Color Hex(string hex)
    {
        hex = hex.TrimStart('#');
        byte a = 255;
        if (hex.Length == 8)
        {
            a = Convert.ToByte(hex[..2], 16);
            hex = hex[2..];
        }
        return Color.FromArgb(a, Convert.ToByte(hex[..2], 16), Convert.ToByte(hex[2..4], 16), Convert.ToByte(hex[4..6], 16));
    }

    /// <summary>Колір з прозорістю (0–1) — як rgba() у CSS.</summary>
    static Color Rgba(byte r, byte g, byte b, double alpha) => Color.FromArgb((byte)Math.Round(alpha * 255), r, g, b);

    static Pair P(string light, string dark) => new(Hex(light), Hex(dark));
    static Pair P(Color light, Color dark) => new(light, dark);

    /// <summary>Усі кольори інтерфейсу. Назви — ролі, а не відтінки: так тему легко змінити в одному місці.</summary>
    public static readonly IReadOnlyDictionary<string, Pair> Colors = new Dictionary<string, Pair>
    {
        // Акцент — вогняно-помаранчевий, як Іскрик (маскот Open Forge); решта кольорів приглушені
        ["Accent"] = P("#C96442", "#D97757"),
        ["AccentHover"] = P("#B5583A", "#E08A6D"),
        ["AccentPressed"] = P("#A04D32", "#C4684A"),
        ["OnAccent"] = P("#FFFFFF", "#FFFFFF"),
        ["Success"] = P("#4E8A5A", "#6CB57F"),
        ["Danger"] = P("#C2412D", "#E5675A"),
        ["Warning"] = P("#C98A2B", "#E0A84A"),
        ["Purple"] = P("#8B6CC1", "#A98ED8"),
        ["Teal"] = P("#3C8C8C", "#5FB0AE"),
        ["Neutral"] = P("#8A887F", "#9C9A92"),
        ["DangerSoft"] = P(Rgba(194, 65, 45, 0.10), Rgba(229, 103, 90, 0.16)),    // тло повідомлення про помилку

        // Поверхні — теплий папір у світлій темі, теплий графіт у темній
        ["WindowBg"] = P("#F5F4ED", "#1F1E1D"),
        ["ContentBg"] = P("#FAF9F5", "#262624"),
        ["CardBg"] = P("#FFFFFF", "#30302E"),
        ["ElevatedBg"] = P("#FFFFFF", "#30302E"),            // меню, аркуші, підказки
        ["SidebarTint"] = P("#F5F4ED", "#1F1E1D"),
        ["SidebarSolid"] = P("#F5F4ED", "#1F1E1D"),
        ["FieldBg"] = P("#FFFFFF", "#30302E"),
        ["CodeBg"] = P("#F5F4ED", "#1F1E1D"),
        ["UserBubble"] = P("#F0EEE6", "#141413"),            // моє повідомлення в чаті
        ["Overlay"] = P(Rgba(20, 20, 19, 0.25), Rgba(0, 0, 0, 0.5)),       // затемнення під аркушем

        // Текст
        ["TextPrimary"] = P("#141413", "#FAF9F5"),
        ["TextSecondary"] = P("#73726C", "#C2C0B6"),
        ["TextTertiary"] = P("#9C9A92", "#85837C"),
        ["TextOnAccentSoft"] = P("#A04D32", "#E8A48C"),

        // Лінії й стани
        ["Separator"] = P(Rgba(31, 30, 29, 0.10), Rgba(250, 249, 245, 0.09)),
        ["CardStroke"] = P(Rgba(31, 30, 29, 0.10), Rgba(250, 249, 245, 0.08)),
        ["FieldStroke"] = P(Rgba(31, 30, 29, 0.15), Rgba(250, 249, 245, 0.14)),
        ["Hover"] = P(Rgba(31, 30, 29, 0.05), Rgba(250, 249, 245, 0.06)),
        ["Pressed"] = P(Rgba(31, 30, 29, 0.09), Rgba(250, 249, 245, 0.10)),
        ["Selected"] = P(Rgba(31, 30, 29, 0.07), Rgba(250, 249, 245, 0.08)),
        ["FocusRing"] = P(Rgba(201, 100, 66, 0.35), Rgba(217, 119, 87, 0.5)),
        ["SegmentTrack"] = P(Rgba(31, 30, 29, 0.06), Rgba(250, 249, 245, 0.07)),
        ["SegmentThumb"] = P("#FFFFFF", "#3D3D3A"),
        ["ToggleOn"] = P("#2C84DB", "#2C84DB"),            // перемикачі — сині, як у Claude
        ["ToggleOff"] = P(Rgba(31, 30, 29, 0.18), Rgba(250, 249, 245, 0.22)),
        ["Knob"] = P("#FFFFFF", "#FFFFFF"),
        ["ScrollThumb"] = P(Rgba(31, 30, 29, 0.25), Rgba(250, 249, 245, 0.25)),
        ["TrackBg"] = P(Rgba(31, 30, 29, 0.07), Rgba(250, 249, 245, 0.10)),
    };
}
