namespace ReaDM.Shell;

// Shared 16x16 line glyphs for the category rail and the row identity tiles.
// Stroke geometry (not fills) keeps the icons legible at 15-16px and lets the
// category accent do the color coding without turning each icon into a block.
internal static class CategoryGlyphs
{
    public const string All = "M1.5,4 H6 L7.5,5.5 H14.5 V13 H1.5 Z";
    public const string Compressed = "M2,4.5 H14 V13.5 H2 Z M2,4.5 L4,2 H12 L14,4.5 M8,4.5 V13.5 M6,7 H7.5 M6,9 H7.5 M6,11 H7.5";
    public const string Documents = "M4,1.5 H10 L13,4.5 V14.5 H4 Z M10,1.5 V4.5 H13 M6.5,7.5 H10.5 M6.5,9.5 H10.5 M6.5,11.5 H9";
    public const string Music = "M5.5,12 V3.5 L12.5,4.8 V10 M5.5,12 A1.8,1.8 0 1 1 3.7,10.2 A1.8,1.8 0 1 1 5.5,12 M12.5,10 A1.8,1.8 0 1 1 10.7,8.2 A1.8,1.8 0 1 1 12.5,10";
    public const string Programs = "M1.5,3 H14.5 V12 H1.5 Z M1.5,6 H14.5 M4,4.5 H4.01 M6,4.5 H6.01";
    public const string Video = "M2,4.5 H14 V12.5 H2 Z M6,6.5 L10.5,8.5 L6,10.5 Z";
    public const string Grabber = "M8,1.5 A6.5,6.5 0 1 1 7.99,1.5 M1.5,8 H14.5 M8,1.5 A8,13 0 0 1 8,14.5 A8,13 0 0 1 8,1.5";
    public const string Queue = "M8,1.5 A6.5,6.5 0 1 1 7.99,1.5 M8,4.5 V8 L10.5,9.5";
    public const string Sync = "M3,10 A5.5,5.5 0 0 1 13,4.5 L14.5,3 M14.5,7 V3 H10.5 M13,6 A5.5,5.5 0 0 1 3,11.5 L1.5,13 M1.5,9 V13 H5.5";
    // User-defined categories: a folder with a plus, distinct from the plain
    // folder used by "All Categories" and the built-in file-type glyphs.
    public const string Custom = "M1.5,4 H6 L7.5,5.5 H14.5 V13 H1.5 Z M8,7.5 V10.5 M6.5,9 H9.5";

    public static string For(string? category) => category switch
    {
        "Compressed" => Compressed,
        "Documents" => Documents,
        "Music" => Music,
        "Programs" => Programs,
        "Video" => Video,
        "Grabber" => Grabber,
        "All" or "General" => All,
        _ => Custom
    };

    public static string AccentFor(string? category) => category switch
    {
        "Compressed" => "#F59E0B",
        "Documents" => "#EF4444",
        "Music" => "#06B6D4",
        "Programs" => "#10B981",
        "Video" => "#3B82F6",
        "Grabber" => "#06B6D4",
        "All" => "#9CA3AF",
        _ => "#9CA3AF"
    };
}
