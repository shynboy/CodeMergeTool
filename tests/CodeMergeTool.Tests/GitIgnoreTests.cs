using System.IO;
using CodeMergeTool.Services;
using Xunit;

namespace CodeMergeTool.Tests;

public sealed class GitIgnoreTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("CodeMergeTool-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private bool Ignored(string rules, string path, bool isFolder = false)
    {
        File.WriteAllText(Path.Combine(_root, ".gitignore"), rules);
        return GitIgnore.None.Enter(_root).IsIgnored(Path.Combine(_root, path), isFolder);
    }

    [Theory]
    [InlineData("*.log", "a/b/c.log", true)]
    [InlineData("/build", "build", true)]
    [InlineData("/build", "src/build", false)]
    [InlineData("docs/*.txt", "docs/a.txt", true)]
    [InlineData("docs/*.txt", "docs/x/a.txt", false)]
    [InlineData("**/temp", "a/temp", true)]
    [InlineData("a/**/z", "a/z", true)]
    [InlineData("a/**/z", "a/b/c/z", true)]
    [InlineData("a/**", "a/b/c", true)]
    [InlineData("file?.cs", "file1.cs", true)]
    [InlineData("[Bb]in", "Bin", true)]
    [InlineData("[!a]x", "bx", true)]
    [InlineData("[!a]x", "ax", false)]
    [InlineData("# note", "# note", false)]
    [InlineData("\\#note", "#note", true)]
    [InlineData("*.log\n!keep.log", "keep.log", false)]
    [InlineData("a.txt   ", "a.txt", true)]
    public void MatchesLikeGit(string rules, string path, bool expected) => Assert.Equal(expected, Ignored(rules, path));

    [Fact]
    public void TrailingSlashMatchesFoldersOnly()
    {
        Assert.True(Ignored("out/", "out", isFolder: true));
        Assert.False(Ignored("out/", "out"));
    }

    [Fact]
    public void DeeperFileOverridesAndParentRepositoryRulesApply()
    {
        Directory.CreateDirectory(Path.Combine(_root, ".git"));
        var sub = Directory.CreateDirectory(Path.Combine(_root, "sub")).FullName;
        File.WriteAllText(Path.Combine(_root, ".gitignore"), "*.log\n/sub/x.txt\n");
        File.WriteAllText(Path.Combine(sub, ".gitignore"), "!keep.log\n");

        var rules = GitIgnore.ForRoot(sub);

        Assert.True(rules.IsIgnored(Path.Combine(sub, "a.log"), false));
        Assert.True(rules.IsIgnored(Path.Combine(sub, "x.txt"), false));
        Assert.False(rules.IsIgnored(Path.Combine(sub, "keep.log"), false));
    }
}
