using CodeMergeTool.Services;
using Xunit;

namespace CodeMergeTool.Tests;

public sealed class ColumnWidthsTests
{
    private static readonly ColumnWidths Start = new(400, 300, 500);

    [Fact]
    public void LeftBorderResizesTheSettingsLast()
    {
        Assert.Equal(new ColumnWidths(500, 300, 400), Start.MoveFilesBorder(100, 300));
        Assert.Equal(new ColumnWidths(350, 300, 550), Start.MoveFilesBorder(-50, 300));

        var wideFiles = Start.MoveFilesBorder(280, 300);
        Assert.Equal(new ColumnWidths(680, 280, 240), wideFiles);
        Assert.Equal(new ColumnWidths(630, 300, 270), wideFiles.MoveFilesBorder(-50, 300));
    }

    [Fact]
    public void RightBorderLeavesTheFilesAlone()
    {
        Assert.Equal(new ColumnWidths(400, 420, 380), Start.MovePreviewBorder(120));
        Assert.Equal(new ColumnWidths(400, 280, 520), Start.MovePreviewBorder(-20));
        Assert.Equal(new ColumnWidths(400, 560, 240), Start.MovePreviewBorder(2000));
        Assert.Equal(new ColumnWidths(400, 260, 540), Start.MovePreviewBorder(-2000));
    }

    [Theory]
    [InlineData(2000)]
    [InlineData(-2000)]
    public void NoColumnGetsSmallerThanItsMinimum(double change)
    {
        var x = Start.MoveFilesBorder(change, 300);
        Assert.Equal(1200, x.Files + x.Settings + x.Preview);
        Assert.True(x is { Files: >= ColumnWidths.MinFiles, Settings: >= ColumnWidths.MinSettings, Preview: >= ColumnWidths.MinPreview });
    }

    [Theory]
    [InlineData(1200, 500)]
    [InlineData(1000, 430)]
    [InlineData(700, 260)]
    public void WideSettingsGiveWayInANarrowWindow(double available, double expected) =>
        Assert.Equal(expected, ColumnWidths.FitSettings(500, available));

    [Fact]
    public void WithoutPreviewTheFilesAndSettingsTradeWidth()
    {
        var start = new ColumnWidths(900, 300, 0);
        Assert.Equal(new ColumnWidths(850, 350, 0), start.MoveFilesBorderWithoutPreview(-50));
        Assert.Equal(new ColumnWidths(940, 260, 0), start.MoveFilesBorderWithoutPreview(500));
        Assert.Equal(new ColumnWidths(330, 870, 0), start.MoveFilesBorderWithoutPreview(-5000));
    }
}
