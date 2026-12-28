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
}
