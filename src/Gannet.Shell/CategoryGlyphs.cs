namespace Gannet.Shell;

// Shared 16x16 line glyphs for the category rail and the row identity tiles.
// Stroke geometry (not fills) keeps the icons legible at 15-16px and lets the
// category accent do the color coding without turning each icon into a block.
internal static class CategoryGlyphs
{
    public const string All = "M1.5,4 H6 L7.5,5.5 H14.5 V13 H1.5 Z";
    public const string Compressed = "M2,4.5 H14 V13.5 H2 Z M2,4.5 L4,2 H12 L14,4.5 M8,4.5 V13.5 M6,7 H7.5 M6,9 H7.5 M6,11 H7.5";
    public const string Documents = "M4,1.5 H10 L13,4.5 V14.5 H4 Z M10,1.5 V4.5 H13 M6.5,7.5 H10.5 M6.5,9.5 H10.5 M6.5,11.5 H9";
    public const string Audio = "M5.5,12 V3.5 L12.5,4.8 V10 M5.5,12 A1.8,1.8 0 1 1 3.7,10.2 A1.8,1.8 0 1 1 5.5,12 M12.5,10 A1.8,1.8 0 1 1 10.7,8.2 A1.8,1.8 0 1 1 12.5,10";
    public const string Installers = "M3,2.5 H13 V6 H3 Z M2,6 H14 V13.5 H2 Z M6,9.5 H10 M8,7.5 V11.5";
    public const string Videos = "M2,4.5 H14 V12.5 H2 Z M6,6.5 L10.5,8.5 L6,10.5 Z";
    // Existing row models still store these legacy category names.
    public const string Music = Audio;
    public const string Programs = Installers;
    public const string Video = Videos;
    public const string Grabber = "M8,1.5 A6.5,6.5 0 1 1 7.99,1.5 M1.5,8 H14.5 M8,1.5 A8,13 0 0 1 8,14.5 A8,13 0 0 1 8,1.5";
    public const string Queue = "M8,1.5 A6.5,6.5 0 1 1 7.99,1.5 M8,4.5 V8 L10.5,9.5";
    public const string Sync = "M3,10 A5.5,5.5 0 0 1 13,4.5 L14.5,3 M14.5,7 V3 H10.5 M13,6 A5.5,5.5 0 0 1 3,11.5 L1.5,13 M1.5,9 V13 H5.5";
    // User-defined categories: a folder with a plus, distinct from the plain
    // folder used by "All Categories" and the built-in file-type glyphs.
    public const string Custom = "M1.5,4 H6 L7.5,5.5 H14.5 V13 H1.5 Z M8,7.5 V10.5 M6.5,9 H9.5";

    public static string For(string? category) => (category ?? "").Trim() switch
    {
        var c when string.Equals(c, "Compressed", StringComparison.OrdinalIgnoreCase) => Compressed,
        var c when string.Equals(c, "Documents", StringComparison.OrdinalIgnoreCase) => Documents,
        var c when string.Equals(c, "Music", StringComparison.OrdinalIgnoreCase) || string.Equals(c, "Audio", StringComparison.OrdinalIgnoreCase) => Audio,
        var c when string.Equals(c, "Programs", StringComparison.OrdinalIgnoreCase) || string.Equals(c, "Installers", StringComparison.OrdinalIgnoreCase) => Installers,
        var c when string.Equals(c, "Video", StringComparison.OrdinalIgnoreCase) || string.Equals(c, "Videos", StringComparison.OrdinalIgnoreCase) => Videos,
        var c when string.Equals(c, "Grabber", StringComparison.OrdinalIgnoreCase) => Grabber,
        var c when string.Equals(c, "All", StringComparison.OrdinalIgnoreCase) || string.Equals(c, "General", StringComparison.OrdinalIgnoreCase) || string.Equals(c, "Other", StringComparison.OrdinalIgnoreCase) => All,
        _ => Custom
    };

    public static string AccentFor(string? category)
        => ThemeManager.IsDark(ThemeManager.CurrentTheme) ? "#DDE1E7" : "#41454C";
}
