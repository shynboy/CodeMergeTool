using System.IO;
using System.Text;
using CodeMergeTool.Models;
using CodeMergeTool.Services;
using CodeMergeTool.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CodeMergeTool.Tests;

public sealed class MainViewModelTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("CodeMergeTool-").FullName;
    private readonly MainViewModel _viewModel = new(
        new DirectoryScannerService(NullLogger<DirectoryScannerService>.Instance),
        new ExportService(NullLogger<ExportService>.Instance),
        NullLogger<MainViewModel>.Instance);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(string name, string content)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private FileTreeNode Node(string name) => _viewModel.Roots[0].DescendantFiles().Single(x => x.Name == name);
    private string[] Names() => _viewModel.Roots[0].DescendantFiles().Select(x => x.Name).Order(StringComparer.Ordinal).ToArray();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EstimateMatchesExportForNonAsciiText(bool severalFiles)
    {
        Write("a.cs", string.Concat(Enumerable.Repeat("Tiếng Việt có dấu đầy đủ ", 400)));
        Write("b.cs", "class B {}");
        await _viewModel.OpenFolderAsync(_root);
        _viewModel.IsMultipleFiles = severalFiles;
        _viewModel.MaxCharactersPerFile = 1000;

        await _viewModel.ExportCommand.ExecuteAsync(null);

        var written = Directory.GetFiles(_viewModel.OutputFolder);
        Assert.Equal(_viewModel.EstimatedOutputFiles, written.Length);
        Assert.Equal(_viewModel.TotalCharacters, written.Sum(x => (long)File.ReadAllText(x).Length));
        Assert.True(_viewModel.HasResult);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExportedFilesAreNotScannedAsSource(bool besideSources)
    {
        Write("a.cs", "class A {}");
        Write("MergedCode_notes.txt", "written by hand");
        await _viewModel.OpenFolderAsync(_root);
        if (besideSources) _viewModel.OutputFolder = _root;
        _viewModel.IsMultipleFiles = true;
        _viewModel.MaxCharactersPerFile = 100;
        await _viewModel.ExportCommand.ExecuteAsync(null);

        await _viewModel.ScanCommand.ExecuteAsync(null);

        Assert.Equal(["MergedCode_notes.txt", "a.cs"], Names());
    }

    [Fact]
    public async Task RescanKeepsSelectionAndExpandedFolders()
    {
        Write("src/a.cs", "a");
        Write("src/b.cs", "b");
        await _viewModel.OpenFolderAsync(_root);
        Node("a.cs").IsChecked = false;
        Node("a.cs").Parent!.IsExpanded = true;
        Write("src/c.cs", "c");

        await _viewModel.ScanCommand.ExecuteAsync(null);

        Assert.False(Node("a.cs").IsChecked);
        Assert.True(Node("b.cs").IsChecked);
        Assert.True(Node("c.cs").IsChecked);
        Assert.True(Node("a.cs").Parent!.IsExpanded);
        Assert.Equal(2, _viewModel.SelectedFiles);
    }

    [Fact]
    public async Task SecretsAndBinaryFilesStartUnselected()
    {
        Write(".env", "PASSWORD=1");
        Write(".env.example", "PASSWORD=");
        Write("a.cs", "a");
        File.WriteAllText(Path.Combine(_root, "utf16.txt"), "text", Encoding.Unicode);
        File.WriteAllBytes(Path.Combine(_root, "icon.ico"), [0, 0, 1, 0, 1, 0]);

        await _viewModel.OpenFolderAsync(_root);

        Assert.False(Node(".env").IsChecked);
        Assert.True(Node(".env").CanSelect);
        Assert.False(Node("icon.ico").CanSelect);
        Assert.Equal(3, _viewModel.SelectedFiles);
        Assert.Equal(4, Node("utf16.txt").CharacterCount);
    }

    [Fact]
    public async Task NewestScanWinsWhenExclusionsChangeQuickly()
    {
        Write("a.cs", "a"); Write("b.md", "b"); Write("docs/c.cs", "c");
        await _viewModel.OpenFolderAsync(_root);

        _viewModel.ExcludeExtensions = ".md";
        _viewModel.ExcludeFolders = "docs";
        for (var i = 0; _viewModel.IsBusy && i < 200; i++) await Task.Delay(20);

        Assert.False(_viewModel.IsBusy);
        Assert.Equal(["a.cs"], Names());
    }

    [Fact]
    public async Task PreviewShowsTextAndExplainsBinaryFiles()
    {
        Write("a.cs", "class A {}");
        File.WriteAllBytes(Path.Combine(_root, "icon.ico"), [0, 1]);
        await _viewModel.OpenFolderAsync(_root);

        await _viewModel.ShowContentAsync(Node("a.cs"));
        Assert.Equal("class A {}", _viewModel.PreviewContent);

        await _viewModel.ShowContentAsync(Node("icon.ico"));
        Assert.Equal("", _viewModel.PreviewContent);
        Assert.Contains("Binary", _viewModel.PreviewNotice);
    }
}
