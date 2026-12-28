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
    private readonly string _settingsFolder = Directory.CreateTempSubdirectory("CodeMergeTool-settings-").FullName;
    private readonly FakeClipboard _clipboard = new();
    private readonly MainViewModel _viewModel;

    public MainViewModelTests() => _viewModel = CreateViewModel();

    private MainViewModel CreateViewModel() => new(
        new DirectoryScannerService(NullLogger<DirectoryScannerService>.Instance),
        new ExportService(NullLogger<ExportService>.Instance),
        _clipboard,
        new SettingsStore(NullLogger<SettingsStore>.Instance, Path.Combine(_settingsFolder, "settings.json")),
        NullLogger<MainViewModel>.Instance);

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
        Directory.Delete(_settingsFolder, recursive: true);
    }

    private sealed class FakeClipboard : IClipboardService
    {
        public string Text { get; private set; } = "";
        public void SetText(string text) => Text = text;
    }

    private void Write(string name, string content)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private FileTreeNode Node(string name) => _viewModel.Roots[0].DescendantFiles().Single(x => x.Name == name);
    private string[] Names() => _viewModel.Roots[0].DescendantFiles().Select(x => x.Name).Order(StringComparer.Ordinal).ToArray();

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task EstimateMatchesExportForNonAsciiText(bool severalFiles, bool markdown)
    {
        _viewModel.IsMarkdown = markdown;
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
        Write("a.cs", new string('a', 3000));
        Write("MergedCode_notes.txt", "written by hand");
        await _viewModel.OpenFolderAsync(_root);
        if (besideSources) _viewModel.OutputFolder = _root;
        _viewModel.IsMultipleFiles = true;
        _viewModel.MaxCharactersPerFile = 1000;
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

    [Fact]
    public async Task CopyStepsThroughThePartsAndStartsAgain()
    {
        Write("a.cs", new string('§', 1500));
        await _viewModel.OpenFolderAsync(_root);
        _viewModel.IsMultipleFiles = true;
        _viewModel.MaxCharactersPerFile = 1000;
        Assert.Equal("Copy part 1 of 3", _viewModel.CopyLabel);

        var copied = new List<string>();
        for (var i = 0; i < 4; i++)
        {
            await _viewModel.CopyCommand.ExecuteAsync(null);
            copied.Add(_clipboard.Text);
        }

        Assert.StartsWith("PROJECT: ", copied[0]);
        Assert.Equal(1500, copied.Take(3).Sum(x => x.Count(c => c == '§')));
        Assert.Contains("(continued)", copied[2]);
        Assert.Equal(copied[0], copied[3]);

        _viewModel.IsMultipleFiles = false;
        Assert.Equal("Copy", _viewModel.CopyLabel);
    }

    [Fact]
    public async Task ProjectChoicesAreRestoredNextTime()
    {
        Write("src/a.cs", "a"); Write("b.cs", "b"); Write(".env", "X=1");
        await _viewModel.OpenFolderAsync(_root);
        Node("a.cs").IsChecked = false;
        Node(".env").IsChecked = true;
        _viewModel.IsMarkdown = true;
        _viewModel.OutputBaseName = "Shop";
        _viewModel.SaveProject();

        var next = CreateViewModel();
        Assert.Equal([_root], next.RecentFolders);
        Assert.True(next.IsMarkdown);
        await next.OpenFolderAsync(_root);

        Assert.Equal("Shop", next.OutputBaseName);
        Assert.Equal([".env", "b.cs"], next.Roots[0].DescendantFiles().Where(x => x.IsChecked == true).Select(x => x.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task MissingRecentFolderIsForgotten()
    {
        var gone = Path.Combine(_root, "gone");
        Write("gone/a.cs", "a");
        await _viewModel.OpenFolderAsync(gone);
        await _viewModel.OpenFolderAsync(_root);
        Directory.Delete(gone, recursive: true);

        await _viewModel.OpenRecentCommand.ExecuteAsync(gone);

        Assert.Equal([_root], _viewModel.RecentFolders);
        Assert.Equal(_root, _viewModel.RootFolder);
    }

    [Fact]
    public async Task GitIgnoredFilesAreLeftOutUntilSwitchedOff()
    {
        Write(".gitignore", "*.log\n"); Write("a.cs", "a"); Write("debug.log", "x");
        await _viewModel.OpenFolderAsync(_root);
        Assert.Equal([".gitignore", "a.cs"], Names());

        _viewModel.UseGitIgnore = false;
        for (var i = 0; _viewModel.IsBusy && i < 200; i++) await Task.Delay(20);
        Assert.Equal([".gitignore", "a.cs", "debug.log"], Names());
    }

    [Fact]
    public void DamagedSettingsFallBackToDefaults()
    {
        File.WriteAllText(Path.Combine(_settingsFolder, "settings.json"), "{ not json");
        Assert.Empty(CreateViewModel().RecentFolders);
    }
}
