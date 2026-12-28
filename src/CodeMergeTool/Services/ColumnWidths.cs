namespace CodeMergeTool.Services;

/// <summary>
/// Widths of the three columns. Dragging either border trades width between the files and the preview;
/// the settings in the middle give way only when the others are at their smallest, and recover first.
/// </summary>
public readonly record struct ColumnWidths(double Files, double Settings, double Preview)
{
    public const double MinFiles = 330, MinSettings = 260, UsualSettings = 300, MinPreview = 240;

    /// <param name="change">How far the border moves to the right; negative moves it to the left.</param>
    public ColumnWidths MoveFilesBorder(double change)
    {
        if (change < 0)
        {
            // The files give width: a narrowed settings column recovers before the preview grows.
            var given = Math.Min(-change, Math.Max(0, Files - MinFiles));
            var recovered = Math.Min(given, Math.Max(0, UsualSettings - Settings));
            return new ColumnWidths(Files - given, Settings + recovered, Preview + given - recovered);
        }
        var fromPreview = Math.Min(change, Math.Max(0, Preview - MinPreview));
        var fromSettings = Math.Min(change - fromPreview, Math.Max(0, Settings - MinSettings));
        return new ColumnWidths(Files + fromPreview + fromSettings, Settings - fromSettings, Preview - fromPreview);
    }

    /// <inheritdoc cref="MoveFilesBorder"/>
    public ColumnWidths MovePreviewBorder(double change)
    {
        // The same rules seen from the other side.
        if (change > 0)
        {
            var given = Math.Min(change, Math.Max(0, Preview - MinPreview));
            var recovered = Math.Min(given, Math.Max(0, UsualSettings - Settings));
            return new ColumnWidths(Files + given - recovered, Settings + recovered, Preview - given);
        }
        var fromFiles = Math.Min(-change, Math.Max(0, Files - MinFiles));
        var fromSettings = Math.Min(-change - fromFiles, Math.Max(0, Settings - MinSettings));
        return new ColumnWidths(Files - fromFiles, Settings - fromSettings, Preview + fromFiles + fromSettings);
    }
}
