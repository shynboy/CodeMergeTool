namespace CodeMergeTool.Services;

/// <summary>
/// Widths of the three columns. The border left of the settings trades width between the files and the preview, and
/// narrows the settings only when the preview is at its smallest. The border right of them never touches the files.
/// </summary>
public readonly record struct ColumnWidths(double Files, double Settings, double Preview)
{
    public const double MinFiles = 330, MinSettings = 260, MinPreview = 240;

    /// <param name="change">How far the border moves to the right; negative moves it to the left.</param>
    /// <param name="usualSettings">Width that narrowed settings return to before the preview grows.</param>
    public ColumnWidths MoveFilesBorder(double change, double usualSettings)
    {
        if (change < 0)
        {
            var given = Math.Min(-change, Math.Max(0, Files - MinFiles));
            var recovered = Math.Min(given, Math.Max(0, usualSettings - Settings));
            return new ColumnWidths(Files - given, Settings + recovered, Preview + given - recovered);
        }
        var fromPreview = Math.Min(change, Math.Max(0, Preview - MinPreview));
        var fromSettings = Math.Min(change - fromPreview, Math.Max(0, Settings - MinSettings));
        return new ColumnWidths(Files + fromPreview + fromSettings, Settings - fromSettings, Preview - fromPreview);
    }

    /// <param name="change">How far the border moves to the right; negative moves it to the left.</param>
    public ColumnWidths MovePreviewBorder(double change)
    {
        var moved = change > 0 ? Math.Min(change, Math.Max(0, Preview - MinPreview)) : -Math.Min(-change, Math.Max(0, Settings - MinSettings));
        return new ColumnWidths(Files, Settings + moved, Preview - moved);
    }

    /// <summary>With the preview off, the files and the settings trade width with each other.</summary>
    public ColumnWidths MoveFilesBorderWithoutPreview(double change)
    {
        var settings = Math.Clamp(Settings - change, MinSettings, Math.Max(MinSettings, Settings + Files - MinFiles));
        return new ColumnWidths(Files + Settings - settings, settings, 0);
    }

    /// <summary>Width for the settings that leaves the other columns their smallest widths.</summary>
    public static double FitSettings(double usualSettings, double available) =>
        Math.Max(MinSettings, Math.Min(usualSettings, available - MinFiles - MinPreview));
}
