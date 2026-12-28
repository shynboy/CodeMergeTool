using CodeMergeTool.Services;
using Xunit;

namespace CodeMergeTool.Tests;

public sealed class ColumnWidthsTests
{
    private static readonly ColumnWidths Start = new(400, 300, 500);

    [Fact]
    public void SettingsKeepTheirWidthWhileTheOthersCanGiveWay()
    {
        Assert.Equal(new ColumnWidths(500, 300, 400), Start.MoveFilesBorder(100));
        Assert.Equal(new ColumnWidths(350, 300, 550), Start.MoveFilesBorder(-50));
        Assert.Equal(new ColumnWidths(500, 300, 400), Start.MovePreviewBorder(100));
        Assert.Equal(new ColumnWidths(350, 300, 550), Start.MovePreviewBorder(-50));
    }

    [Fact]
    public void SettingsShrinkLastAndRecoverFirst()
    {
        var wideFiles = Start.MoveFilesBorder(280);
        Assert.Equal(new ColumnWidths(680, 280, 240), wideFiles);
        Assert.Equal(new ColumnWidths(630, 300, 270), wideFiles.MoveFilesBorder(-50));

        var widePreview = Start.MovePreviewBorder(-100);
        Assert.Equal(new ColumnWidths(330, 270, 600), widePreview);
        Assert.Equal(new ColumnWidths(350, 300, 550), widePreview.MovePreviewBorder(50));
    }

    [Theory]
    [InlineData(2000)]
    [InlineData(-2000)]
    public void NoColumnGetsSmallerThanItsMinimum(double change)
    {
        foreach (var x in new[] { Start.MoveFilesBorder(change), Start.MovePreviewBorder(change) })
        {
            Assert.Equal(1200, x.Files + x.Settings + x.Preview);
            Assert.True(x is { Files: >= ColumnWidths.MinFiles, Settings: >= ColumnWidths.MinSettings, Preview: >= ColumnWidths.MinPreview });
        }
    }
}
