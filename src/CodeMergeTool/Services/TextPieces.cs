namespace CodeMergeTool.Services;

/// <summary>Divides a long text into pieces that are shown one after the other.</summary>
public static class TextPieces
{
    public const int PieceLength = 100_000;

    /// <summary>
    /// End of the piece that starts at a position and holds at least the text up to another one.
    /// Pieces end after a line, except within a line that is longer than a piece.
    /// </summary>
    public static int EndOfPiece(string text, int start, int atLeast = 0)
    {
        var target = Math.Max(start, atLeast) + (long)PieceLength;
        if (target >= text.Length) return text.Length;
        var window = (int)Math.Min(PieceLength, text.Length - target);
        var lineEnd = text.IndexOf('\n', (int)target, window);
        if (lineEnd >= 0) return lineEnd + 1;
        var end = (int)target + window;
        return end < text.Length && char.IsLowSurrogate(text[end]) ? end + 1 : end;
    }
}
