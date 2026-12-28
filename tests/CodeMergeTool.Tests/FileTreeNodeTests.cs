using System.Globalization;
using CodeMergeTool.Models;
using Xunit;

namespace CodeMergeTool.Tests;

public class FileTreeNodeTests
{
    [Fact]
    public void ParentBecomesIndeterminateWhenChildrenDiffer()
    {
        var parent = new FileTreeNode("root", "root", true);
        var first = new FileTreeNode("a.cs", "a.cs", false);
        var second = new FileTreeNode("b.cs", "b.cs", false);
        parent.AddChild(first); parent.AddChild(second);
        first.IsChecked = false;
        Assert.Null(parent.IsChecked);
    }

    [Fact]
    public void CheckingParentChecksAllDescendants()
    {
        var parent = new FileTreeNode("root", "root", true);
        var child = new FileTreeNode("folder", "folder", true);
        var file = new FileTreeNode("a.cs", "a.cs", false);
        parent.AddChild(child); child.AddChild(file);
        parent.IsChecked = false;
        Assert.False(file.IsChecked);
    }

    [Fact]
    public void BulkSelectionSkipsBinaryAndSensitiveFiles()
    {
        var root = new FileTreeNode("root", "root", true);
        var code = new FileTreeNode("a.cs", "a.cs", false);
        var binary = new FileTreeNode("a.bin", "a.bin", false) { IsBinary = true };
        var secret = new FileTreeNode(".env", ".env", false) { IsSensitive = true };
        root.AddChild(code); root.AddChild(binary); root.AddChild(secret);
        root.RestoreSelection(_ => null);
        Assert.Equal([true, false, false], new[] { code.IsChecked, binary.IsChecked, secret.IsChecked });

        root.IsChecked = false;
        root.IsChecked = true;
        Assert.Equal([true, false, false], new[] { code.IsChecked, binary.IsChecked, secret.IsChecked });

        secret.IsChecked = true;
        Assert.True(root.IsChecked);
    }

    [Fact]
    public void SelectionChangedIsRaisedOncePerChange()
    {
        var root = new FileTreeNode("root", "root", true);
        for (var i = 0; i < 50; i++) root.AddChild(new FileTreeNode($"{i}.cs", $"{i}.cs", false));
        var raised = 0;
        root.SelectionChanged += () => raised++;
        root.IsChecked = false;
        root.Children[3].IsChecked = true;
        Assert.Equal(2, raised);
    }

    [Fact]
    public void BulkSelectionFollowsTheFilter()
    {
        var root = new FileTreeNode("root", "root", true);
        var match = new FileTreeNode("service.cs", "service.cs", false);
        var other = new FileTreeNode("other.cs", "other.cs", false);
        root.AddChild(match); root.AddChild(other);
        root.ApplyFilter("service");
        root.SetVisibleFilesChecked(false);
        Assert.False(match.IsChecked);
        Assert.True(other.IsChecked);
    }

    [Fact]
    public void FilterShowsContentsOfMatchingFolderAndRestoresExpansion()
    {
        var root = new FileTreeNode("root", "root", true) { IsExpanded = true };
        var folder = new FileTreeNode("services", "services", true);
        var inner = new FileTreeNode("inner", "inner", true);
        var file = new FileTreeNode("a.cs", "a.cs", false);
        root.AddChild(folder); folder.AddChild(inner); inner.AddChild(file);

        root.ApplyFilter("SERVICES");
        Assert.True(file.IsVisible);
        root.ApplyFilter("a.cs");
        Assert.True(folder.IsExpanded && inner.IsExpanded);
        root.ApplyFilter("");
        Assert.False(folder.IsExpanded || inner.IsExpanded);
        Assert.True(root.IsExpanded);
    }

    [Fact]
    public void FolderTokensAddUpItsTextFiles()
    {
        var root = new FileTreeNode("root", "root", true);
        var folder = new FileTreeNode("src", "src", true);
        root.AddChild(folder);
        folder.AddChild(new FileTreeNode("a.cs", "a.cs", false) { CharacterCount = 3500 });
        folder.AddChild(new FileTreeNode("vi.md", "vi.md", false) { CharacterCount = 1500, NonAsciiCount = 1500 });
        root.AddChild(new FileTreeNode("logo.ico", "logo.ico", false, 9999) { IsBinary = true });

        Assert.Equal([1000, 1000], folder.Children.Select(x => x.Tokens));
        Assert.Equal((2000, 2000), (folder.Tokens, root.Tokens));
        Assert.Equal("", root.Children[1].TokenText);
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(999, "999")]
    [InlineData(1234, "1.2K")]
    [InlineData(9960, "10K")]
    [InlineData(999_499, "999K")]
    [InlineData(999_500, "1.0M")]
    public void TokenCountsAreShortened(long tokens, string expected)
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try { Assert.Equal(expected, TokenEstimate.Shorten(tokens)); }
        finally { CultureInfo.CurrentCulture = culture; }
    }
}
