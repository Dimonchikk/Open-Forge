// Open Forge — палітра в стилі Apple (системні кольори macOS/iOS) для світлої й темної теми.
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
        // Системні акценти
        ["Accent"] = P("#007AFF", "#0A84FF"),
        ["AccentHover"] = P("#0A6CE0", "#409CFF"),
        ["AccentPressed"] = P("#0060CC", "#0071E3"),
        ["OnAccent"] = P("#FFFFFF", "#FFFFFF"),
        ["Success"] = P("#34C759", "#30D158"),
        ["Danger"] = P("#FF3B30", "#FF453A"),
        ["Warning"] = P("#FF9500", "#FF9F0A"),
        ["Purple"] = P("#AF52DE", "#BF5AF2"),
        ["Teal"] = P("#30B0C7", "#40C8E0"),
        ["Neutral"] = P("#8E8E93", "#98989D"),
        ["DangerSoft"] = P(Rgba(255, 59, 48, 0.10), Rgba(255, 69, 58, 0.16)),     // тло повідомлення про помилку

        // Поверхні
        ["WindowBg"] = P("#F5F5F7", "#1C1C1E"),
        ["ContentBg"] = P("#FFFFFF", "#1E1E20"),
        ["CardBg"] = P("#FFFFFF", "#2C2C2E"),
        ["ElevatedBg"] = P("#FCFCFD", "#323234"),           // меню, аркуші, підказки
        ["SidebarTint"] = P(Rgba(246, 246, 248, 0.55), Rgba(30, 30, 32, 0.45)),   // поверх Mica
        ["SidebarSolid"] = P("#EDEDF0", "#252527"),         // без Mica (Windows 10)
        ["FieldBg"] = P("#FFFFFF", "#2C2C2E"),
        ["CodeBg"] = P("#F5F5F7", "#161618"),
        ["Overlay"] = P(Rgba(0, 0, 0, 0.22), Rgba(0, 0, 0, 0.45)),          // затемнення під аркушем

        // Текст
        ["TextPrimary"] = P("#1D1D1F", "#F5F5F7"),
        ["TextSecondary"] = P("#6E6E73", "#98989D"),
        ["TextTertiary"] = P("#A1A1A6", "#6C6C70"),
        ["TextOnAccentSoft"] = P("#0060CC", "#64B0FF"),

        // Лінії й стани
        ["Separator"] = P(Rgba(0, 0, 0, 0.08), Rgba(255, 255, 255, 0.08)),
        ["CardStroke"] = P(Rgba(0, 0, 0, 0.05), Rgba(255, 255, 255, 0.09)),
        ["FieldStroke"] = P(Rgba(0, 0, 0, 0.12), Rgba(255, 255, 255, 0.12)),
        ["Hover"] = P(Rgba(0, 0, 0, 0.05), Rgba(255, 255, 255, 0.07)),
        ["Pressed"] = P(Rgba(0, 0, 0, 0.09), Rgba(255, 255, 255, 0.11)),
        ["Selected"] = P(Rgba(0, 0, 0, 0.08), Rgba(255, 255, 255, 0.10)),
        ["FocusRing"] = P(Rgba(0, 122, 255, 0.35), Rgba(10, 132, 255, 0.5)),
        ["SegmentTrack"] = P(Rgba(118, 118, 128, 0.12), Rgba(118, 118, 128, 0.24)),
        ["SegmentThumb"] = P("#FFFFFF", "#636366"),
        ["ToggleOff"] = P(Rgba(120, 120, 128, 0.20), Rgba(120, 120, 128, 0.36)),
        ["Knob"] = P("#FFFFFF", "#FFFFFF"),
        ["ScrollThumb"] = P(Rgba(0, 0, 0, 0.28), Rgba(255, 255, 255, 0.30)),
        ["TrackBg"] = P(Rgba(0, 0, 0, 0.07), Rgba(255, 255, 255, 0.10)),
    };
}
