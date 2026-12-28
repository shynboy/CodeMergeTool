using CodeMergeTool.Services;
using Xunit;

namespace CodeMergeTool.Tests;

public sealed class TextPiecesTests
{
    private const int Length = TextPieces.PieceLength;

    [Fact]
    public void PiecesEndAfterALineAndReachTheEnd()
    {
        Assert.Equal(5, TextPieces.EndOfPiece("short", 0));
        var text = new string('a', Length + 50) + "\r\n" + new string('b', Length * 2);
        Assert.Equal(Length + 52, TextPieces.EndOfPiece(text, 0));
        Assert.Equal(text.Length, TextPieces.EndOfPiece(text, 0, atLeast: Length * 2));
    }

    [Fact]
    public void VeryLongLinesAreDividedBetweenCharacters()
    {
        var text = "a" + string.Concat(Enumerable.Repeat("\U0001F600", Length * 2));
        var end = TextPieces.EndOfPiece(text, 0);
        Assert.InRange(end, Length * 2, Length * 2 + 1);
        Assert.False(char.IsLowSurrogate(text[end]));
    }
}
