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
        new ExportHistory(NullLogger<ExportHistory>.Instance, Path.Combine(_settingsFolder, "export-totals.json")),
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
        await _viewModel.OpenFoldersAsync(_root);
        _viewModel.Mode = severalFiles ? ExportMode.SizeLimit : ExportMode.SingleFile;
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
        await _viewModel.OpenFoldersAsync(_root);
        if (besideSources) _viewModel.OutputFolder = _root;
        _viewModel.Mode = ExportMode.SizeLimit;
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
        await _viewModel.OpenFoldersAsync(_root);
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

        await _viewModel.OpenFoldersAsync(_root);

        Assert.False(Node(".env").IsChecked);
        Assert.True(Node(".env").CanSelect);
        Assert.False(Node("icon.ico").CanSelect);
        Assert.Equal(3, _viewModel.SelectedFiles);
        Assert.Equal(4, Node("utf16.txt").CharacterCount);
    }

    [Fact]
    public void NewestScanWinsWhenExclusionsChangeQuickly() => OneThread.Run(async () =>
    {
        Write("a.cs", "a"); Write("b.md", "b"); Write("docs/c.cs", "c");
        await _viewModel.OpenFoldersAsync(_root);

        _viewModel.ExcludeExtensions = ".md";
        _viewModel.ExcludeFolders = "docs";
        for (var i = 0; _viewModel.IsBusy && i < 200; i++) await Task.Delay(20);

        Assert.False(_viewModel.IsBusy);
        Assert.Equal(["a.cs"], Names());
    });

    [Fact]
    public async Task PreviewShowsTextAndExplainsBinaryFiles()
    {
        Write("a.cs", "class A {}");
        File.WriteAllBytes(Path.Combine(_root, "icon.ico"), [0, 1]);
        await _viewModel.OpenFoldersAsync(_root);

        await _viewModel.ShowContentAsync(Node("a.cs"));
        Assert.Equal("class A {}", _viewModel.PreviewContent);
        Assert.Equal(_viewModel.PreviewNode!.FullPath, _viewModel.StatusMessage);

        await _viewModel.ShowContentAsync(Node("icon.ico"));
        Assert.Equal("", _viewModel.PreviewContent);
        Assert.Contains("Binary", _viewModel.PreviewNotice);
    }

    [Fact]
    public async Task CopyStepsThroughThePartsAndStartsAgain()
    {
        Write("a.cs", new string('§', 1500));
        await _viewModel.OpenFoldersAsync(_root);
        _viewModel.Mode = ExportMode.SizeLimit;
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

        _viewModel.Mode = ExportMode.SingleFile;
        Assert.Equal("Copy", _viewModel.CopyLabel);
    }

    [Fact]
    public async Task ProjectChoicesAreRestoredNextTime()
    {
        Write("src/a.cs", "a"); Write("b.cs", "b"); Write(".env", "X=1");
        await _viewModel.OpenFoldersAsync(_root);
        Node("a.cs").IsChecked = false;
        Node(".env").IsChecked = true;
        _viewModel.IsMarkdown = true;
        _viewModel.OutputBaseName = "Shop";
        _viewModel.SaveProject();

        var next = CreateViewModel();
        Assert.Equal([_root], next.RecentProjects.Single().Folders);
        Assert.True(next.IsMarkdown);
        await next.OpenFoldersAsync(_root);

        Assert.Equal("Shop", next.OutputBaseName);
        Assert.Equal([".env", "b.cs"], next.Roots[0].DescendantFiles().Where(x => x.IsChecked == true).Select(x => x.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task MissingRecentFolderIsForgotten()
    {
        var gone = Path.Combine(_root, "gone");
        Write("gone/a.cs", "a");
        await _viewModel.OpenFoldersAsync(gone);
        var recent = _viewModel.RecentProjects.Single();
        await _viewModel.OpenFoldersAsync(_root);
        Directory.Delete(gone, recursive: true);

        await _viewModel.OpenRecentCommand.ExecuteAsync(recent);

        Assert.Equal([_root], _viewModel.RecentProjects.Single().Folders);
        Assert.Equal(_root, _viewModel.FolderSummary);
    }

    [Fact]
    public async Task GitIgnoredFilesAreLeftOutUntilSwitchedOff()
    {
        Write(".gitignore", "*.log\n"); Write("a.cs", "a"); Write("debug.log", "x");
        await _viewModel.OpenFoldersAsync(_root);
        Assert.Equal([".gitignore", "a.cs"], Names());

        _viewModel.UseGitIgnore = false;
        for (var i = 0; _viewModel.IsBusy && i < 200; i++) await Task.Delay(20);
        Assert.Equal([".gitignore", "a.cs", "debug.log"], Names());
    }

    [Fact]
    public void DamagedSettingsFallBackToDefaults()
    {
        File.WriteAllText(Path.Combine(_settingsFolder, "settings.json"), "{ not json");
        Assert.Empty(CreateViewModel().RecentProjects);
    }

    [Fact]
    public async Task SeveralFoldersMergeTogetherUnderTheirOwnNames()
    {
        Write("one/api/a.cs", "a"); Write("two/api/a.cs", "b"); Write("web/c.cs", "c");
        string one = Path.Combine(_root, "one", "api"), two = Path.Combine(_root, "two", "api"), web = Path.Combine(_root, "web");
        await _viewModel.OpenFoldersAsync(one, two);
        _viewModel.Roots[0].DescendantFiles().Single().IsChecked = false;
        await _viewModel.AddFoldersAsync(web);

        Assert.Equal(["api", "api (2)", "web"], _viewModel.Roots.Select(x => x.Name));
        Assert.Equal(2, _viewModel.SelectedFiles);
        await _viewModel.CopyCommand.ExecuteAsync(null);
        Assert.Contains("FILE: api (2)/a.cs", _clipboard.Text);
        Assert.Contains("FILE: web/c.cs", _clipboard.Text);
        Assert.Equal(_viewModel.TotalCharacters, _clipboard.Text.Length);

        await _viewModel.RemoveFolderCommand.ExecuteAsync(_viewModel.Roots[1]);
        Assert.Equal([one, web], _viewModel.RecentProjects.Single().Folders);
        Assert.Equal(1, _viewModel.SelectedFiles);

        var next = CreateViewModel();
        await next.OpenRecentCommand.ExecuteAsync(next.RecentProjects.Single());
        Assert.Equal(["api", "web"], next.Roots.Select(x => x.Name));
        Assert.Equal(1, next.SelectedFiles);
    }

    [Fact]
    public async Task FolderInsideAnotherIsNotMergedTwice()
    {
        Write("src/a.cs", "a"); Write("src-old/b.cs", "b");
        var src = Path.Combine(_root, "src");
        await _viewModel.OpenFoldersAsync(src);
        await _viewModel.AddFoldersAsync(Path.Combine(_root, "src-old"));
        Assert.Equal(2, _viewModel.Roots.Count);

        await _viewModel.AddFoldersAsync(_root);
        Assert.Equal(_root, _viewModel.FolderSummary);
        await _viewModel.AddFoldersAsync(src);
        Assert.Single(_viewModel.Roots);
    }

    [Fact]
    public async Task FileTypesSelectAcrossFoldersAndShowMixedState()
    {
        Write("one/a.cs", "a"); Write("one/b.CS", "b"); Write("one/c.md", "c"); Write("one/.env", "X=1");
        Write("two/d.cs", "d"); Write("two/LICENSE", "l");
        await _viewModel.OpenFoldersAsync(Path.Combine(_root, "one"), Path.Combine(_root, "two"));
        FileTypeGroup Type(string extension) => _viewModel.FileTypes.Single(x => x.Extension == extension);

        Assert.Equal([(".cs", 3), ("", 1), (".md", 1)], _viewModel.FileTypes.Select(x => (x.Extension, x.Count)));

        _viewModel.SelectAllFileTypesCommand.Execute("None");
        Type(".cs").IsChecked = true;
        Assert.Equal(["a.cs", "b.CS", "d.cs"], _viewModel.Roots.SelectMany(x => x.DescendantFiles()).Where(x => x.IsChecked == true).Select(x => x.Name).Order());

        _viewModel.Roots[1].DescendantFiles().Single(x => x.Name == "d.cs").IsChecked = false;
        Assert.Null(Type(".cs").IsChecked);
        Type(".cs").IsChecked = false;
        Assert.Equal(0, _viewModel.SelectedFiles);
    }

    [Fact]
    public async Task SplittingIntoFiveFilesWritesFiveEvenFiles()
    {
        for (var i = 0; i < 12; i++) Write($"f{i}.cs", new string('x', 900 + 700 * (i % 4)));
        await _viewModel.OpenFoldersAsync(_root);
        _viewModel.Mode = ExportMode.FixedCount;
        _viewModel.PartCount = 5;
        Assert.Equal(5, _viewModel.EstimatedOutputFiles);

        await _viewModel.ExportCommand.ExecuteAsync(null);

        var sizes = Directory.GetFiles(_viewModel.OutputFolder).Select(x => new FileInfo(x).Length).ToList();
        Assert.Equal(5, sizes.Count);
        Assert.All(sizes, x => Assert.InRange(x, sizes.Average() * 0.75, sizes.Average() * 1.25));

        _viewModel.PartCount = 1;
        await _viewModel.CopyCommand.ExecuteAsync(null);
        Assert.Equal("", _clipboard.Text);
    }

    [Fact]
    public async Task OutputPreviewEqualsTheExportedFile()
    {
        for (var i = 0; i < 6; i++) Write($"f{i}.cs", new string((char)('p' + i), 2000));
        await _viewModel.OpenFoldersAsync(_root);
        _viewModel.Mode = ExportMode.FixedCount;
        _viewModel.PartCount = 3;
        var output = _viewModel.OutputFiles[1];

        await _viewModel.PreviewOutputCommand.ExecuteAsync(output);
        var preview = _viewModel.PreviewContent;
        Assert.Equal(output.Name, _viewModel.PreviewTitle);
        Assert.False(Directory.Exists(_viewModel.OutputFolder));

        await _viewModel.ExportCommand.ExecuteAsync(null);
        Assert.Equal(File.ReadAllText(Path.Combine(_viewModel.OutputFolder, output.Name)), preview);

        _viewModel.PartCount = 2;
        Assert.Equal("", _viewModel.PreviewContent);
        Assert.Contains("changed", _viewModel.PreviewNotice);

        await _viewModel.ShowContentAsync(Node("f0.cs"));
        _viewModel.PartCount = 3;
        Assert.Equal("f0.cs", _viewModel.PreviewTitle);
        Assert.NotEqual("", _viewModel.PreviewContent);
    }

    [Fact]
    public async Task ExportTotalsAddUpOverWindowsAndSessions()
    {
        for (var i = 0; i < 4; i++) Write($"f{i}.cs", new string('x', 4000));
        await _viewModel.OpenFoldersAsync(_root);
        Assert.Equal(new ExportTotals(), _viewModel.ExportTotals);
        var other = CreateViewModel();
        await other.OpenFoldersAsync(_root);

        await _viewModel.ExportCommand.ExecuteAsync(null);
        var once = _viewModel.ExportTotals;
        Assert.Equal(1, once.Exports);
        Assert.Equal(_viewModel.OutputFiles.Sum(x => (long)x.Size.Tokens), once.Tokens);

        // Only ticked output files are written, so only they count.
        other.Mode = ExportMode.FixedCount;
        other.PartCount = 2;
        other.OutputFiles[0].IsIncluded = false;
        await other.ExportCommand.ExecuteAsync(null);
        Assert.Equal(new ExportTotals(2, once.Tokens + other.OutputFiles[1].Size.Tokens), other.ExportTotals);
        Assert.Equal(other.ExportTotals, CreateViewModel().ExportTotals);

        await _viewModel.CopyCommand.ExecuteAsync(null);
        File.WriteAllText(Path.Combine(_settingsFolder, "export-totals.json"), "{ broken");
        await _viewModel.ExportCommand.ExecuteAsync(null);
        Assert.Equal(2, _viewModel.ExportTotals.Exports);
        Assert.Equal(_viewModel.ExportTotals, CreateViewModel().ExportTotals);
    }

    [Fact]
    public async Task TurningThePreviewOffLetsGoOfItsTextAndOnBringsItBack()
    {
        Write("a.cs", "class A {}"); Write("b.cs", "class B {}");
        await _viewModel.OpenFoldersAsync(_root);
        await _viewModel.PreviewOutputCommand.ExecuteAsync(_viewModel.OutputFiles[0]);
        var output = _viewModel.PreviewContent;

        _viewModel.IsPreviewOn = false;
        Assert.Equal("", _viewModel.PreviewContent);
        Assert.Empty(_viewModel.PreviewSpans);
        await _viewModel.PreviewOutputCommand.ExecuteAsync(_viewModel.OutputFiles[0]);
        Assert.Equal("", _viewModel.PreviewContent);
        _viewModel.IsPreviewOn = true;
        await (_viewModel.PreviewOutputCommand.ExecutionTask ?? Task.CompletedTask);
        Assert.Equal(output, _viewModel.PreviewContent);

        _viewModel.IsPreviewOn = false;
        await _viewModel.ShowContentAsync(Node("a.cs"));
        Assert.Equal("", _viewModel.PreviewContent);
        Assert.Equal([1], HighlightedParts());
        await _viewModel.CopyCommand.ExecuteAsync(null);
        Assert.Contains("class A {}", _clipboard.Text);
        Assert.False(CreateViewModel().IsPreviewOn);
    }

    [Fact]
    public async Task LongPreviewsShowMoreUntilTheEnd()
    {
        var code = string.Concat(Enumerable.Range(0, 30_000).Select(x => $"var a{x};\n"));
        Write("a.cs", code); Write("b.cs", "class B {}");
        await _viewModel.OpenFoldersAsync(_root);
        var text = "";
        int? position = null;
        _viewModel.PreviewExtended += x => text += x;
        _viewModel.PositionRequested += x => position = x;
        int ShowAll()
        {
            for (var pieces = 1; ; pieces++)
            {
                var before = text.Length;
                _viewModel.ShowMorePreview();
                if (text.Length == before) return pieces;
            }
        }

        await _viewModel.ShowContentAsync(Node("a.cs"));
        text = _viewModel.PreviewContent;
        Assert.InRange(text.Length, TextPieces.PieceLength, TextPieces.PieceLength + 20);
        Assert.EndsWith("\n", text);
        Assert.Contains($"of {code.Length:N0}", _viewModel.PreviewNotice);
        Assert.InRange(ShowAll(), 3, 5);
        Assert.Equal(code, text);
        Assert.Equal("", _viewModel.PreviewNotice);

        // The last file starts far beyond the first piece.
        await _viewModel.ShowContentAsync(Node("b.cs"));
        await _viewModel.PreviewOutputCommand.ExecuteAsync(_viewModel.OutputFiles[0]);
        text = _viewModel.PreviewContent;
        Assert.Contains("class B {}", text[position!.Value..]);
        Assert.True(position > code.Length);
        ShowAll();
        await _viewModel.ExportCommand.ExecuteAsync(null);
        Assert.Equal(File.ReadAllText(Path.Combine(_viewModel.OutputFolder, _viewModel.OutputFiles[0].Name)), text);

        await _viewModel.ShowContentAsync(Node("a.cs"));
        await _viewModel.ShowContentAsync(Node("b.cs"));
        text = "";
        _viewModel.ShowMorePreview();
        Assert.Equal("", text);
    }

    [Fact]
    public async Task ClickingInTheOutputPreviewShowsTheFileInTheTree()
    {
        Write("src/deep/a.cs", new string('x', 3000)); Write("src/b.cs", new string('y', 3000)); Write("c.md", new string('z', 3000));
        await _viewModel.OpenFoldersAsync(_root);
        _viewModel.Mode = ExportMode.FixedCount;
        _viewModel.PartCount = 3;
        FileTreeNode? revealed = null;
        _viewModel.RevealRequested += x => revealed = x;

        for (var part = 0; part < 3; part++)
        {
            await _viewModel.PreviewOutputCommand.ExecuteAsync(_viewModel.OutputFiles[part]);
            Assert.Equal([part + 1], HighlightedParts());
            var text = _viewModel.PreviewContent;
            Assert.All(_viewModel.PreviewSpans, x => Assert.Matches("^(x+|y+|z+)$", text[x.Start..x.End]));
            Assert.NotEmpty(_viewModel.PreviewSpans);
            foreach (var (content, name) in new[] { ("xxx", "a.cs"), ("yyy", "b.cs"), ("zzz", "c.md") })
            {
                Assert.Equal(text.Contains(content), Node(name).IsInPreview);
                if (!text.Contains(content)) continue;
                _viewModel.RevealAt(text.IndexOf(content, StringComparison.Ordinal));
                Assert.Same(Node(name), revealed);
            }
        }

        await _viewModel.PreviewOutputCommand.ExecuteAsync(_viewModel.OutputFiles[0]);
        _viewModel.SearchText = "c.md";
        _viewModel.RevealAt(_viewModel.PreviewContent.IndexOf("a.cs", StringComparison.Ordinal));
        Assert.Same(Node("a.cs"), revealed);
        Assert.True(revealed!.IsRevealed && revealed.IsVisible && revealed.Parent!.IsExpanded && revealed.Parent.Parent!.IsExpanded);
        _viewModel.RevealAt(_viewModel.PreviewContent.IndexOf("deep/", StringComparison.Ordinal));
        Assert.Equal("deep", revealed.Name);

        await _viewModel.ShowContentAsync(Node("b.cs"));
        Assert.DoesNotContain(_viewModel.Roots.SelectMany(x => x.DescendantFiles().Concat(x.DescendantFolders())), x => x.IsInPreview || x.IsRevealed);
    }

    private IEnumerable<int> HighlightedParts() => _viewModel.OutputFiles.Where(x => x.IsHighlighted).Select(x => x.Part);

    [Fact]
    public async Task ShowingASourceFileHighlightsTheOutputFilesThatTakeIt()
    {
        Write("a.cs", new string('x', 3000)); Write("b.cs", new string('y', 3000)); Write("c.cs", new string('z', 25000));
        await _viewModel.OpenFoldersAsync(_root);
        _viewModel.IncludeStructure = false;
        _viewModel.Mode = ExportMode.SizeLimit;
        _viewModel.MaxCharactersPerFile = 10000;
        OutputFile? scrolledTo = null;
        int? position = null;
        _viewModel.OutputRevealRequested += x => scrolledTo = x;
        _viewModel.PositionRequested += x => position = x;

        await _viewModel.ShowContentAsync(Node("c.cs"));
        Assert.Equal(3, HighlightedParts().Count());
        Assert.Equal(HighlightedParts().First(), scrolledTo!.Part);
        Assert.StartsWith("Divided over", _viewModel.PreviewDestination);

        await _viewModel.ShowContentAsync(Node("b.cs"));
        var target = _viewModel.OutputFiles[Assert.Single(HighlightedParts()) - 1];
        Assert.Contains(target.Name, _viewModel.PreviewDestination);

        await _viewModel.PreviewOutputCommand.ExecuteAsync(target);
        Assert.Contains("b.cs", _viewModel.PreviewContent[position!.Value..(position.Value + 80)]);
        Assert.True(Node("b.cs").IsRevealed);

        await _viewModel.ShowContentAsync(Node("b.cs"));
        Node("b.cs").IsChecked = false;
        Assert.Empty(HighlightedParts());
        Assert.StartsWith("Not selected", _viewModel.PreviewDestination);
    }

    [Fact]
    public async Task OnlyTickedOutputFilesAreExportedAndCopied()
    {
        for (var i = 0; i < 8; i++) Write($"f{i}.cs", new string('é', 2000));
        await _viewModel.OpenFoldersAsync(_root);
        _viewModel.Mode = ExportMode.FixedCount;
        _viewModel.PartCount = 4;
        Assert.True(_viewModel.AllOutputFilesIncluded);
        var sizes = _viewModel.OutputFiles.Select(x => x.Size.Bytes).ToList();

        _viewModel.OutputFiles[0].IsIncluded = _viewModel.OutputFiles[2].IsIncluded = false;
        Assert.Null(_viewModel.AllOutputFilesIncluded);
        Assert.Equal("2 of 4", _viewModel.OutputFileCount);

        var copied = new List<string>();
        for (var i = 0; i < 3; i++) { await _viewModel.CopyCommand.ExecuteAsync(null); copied.Add(_clipboard.Text); }
        Assert.Equal(copied[0], copied[2]);

        await _viewModel.ExportCommand.ExecuteAsync(null);
        var written = Directory.GetFiles(_viewModel.OutputFolder).Order().ToList();
        Assert.Equal(new[] { 1, 3 }.Select(x => _viewModel.OutputFiles[x].Name), written.Select(Path.GetFileName));
        Assert.Equal(new[] { sizes[1], sizes[3] }, written.Select(x => new FileInfo(x).Length));
        Assert.Equal(FileTreeNode.FormatSize(sizes[1] + sizes[3]), _viewModel.TotalSize);
        Assert.Equal(copied.Take(2), written.Select(File.ReadAllText));
        Assert.Contains("Merged 4 files into 2 output", _viewModel.ResultMessage);
        Assert.Equal(_viewModel.TotalCharacters, copied.Take(2).Sum(x => (long)x.Length));

        // The same content under another name keeps the ticks; other content clears them.
        _viewModel.OutputBaseName = "Other";
        Assert.Equal("2 of 4", _viewModel.OutputFileCount);
        _viewModel.PartCount = 3;
        Assert.Equal("3", _viewModel.OutputFileCount);

        _viewModel.AllOutputFilesIncluded = false;
        Assert.False(_viewModel.CanExport);
        await _viewModel.ExportCommand.ExecuteAsync(null);
        Assert.StartsWith("Tick", _viewModel.StatusMessage);
    }
}
