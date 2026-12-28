using System.Windows.Media;

namespace PadForge.Common.Themes;

internal readonly record struct AppColorPalette(Color? Primary, Color? Secondary, Color? Tertiary)
{
    internal bool IsDefault => Primary == null && Secondary == null && Tertiary == null;

    internal static string SaveColor(Color? color) => color.HasValue ? ThemeColor.Format(color.Value) : null;

    internal static AppColorPalette Parse(string primary, string secondary, string tertiary)
    {
        static Color? Read(string hex) => ThemeColor.TryParse(hex, out var color) ? color : null;
        return new(Read(primary), Read(secondary), Read(tertiary));
    }

    internal ThemeSeeds Seeds(bool dark) => new()
    {
        Dark = dark, Accent = Primary, Secondary = Secondary, Attention = Tertiary, OnlyChosenColors = true,
    };
}
