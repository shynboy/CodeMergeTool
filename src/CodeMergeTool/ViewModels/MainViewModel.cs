using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using CodeMergeTool.Models;
using CodeMergeTool.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace CodeMergeTool.ViewModels;

public sealed record RecentProject(IReadOnlyList<string> Folders)
{
    public string Label => Folders.Count == 1 ? Folders[0] : $"{Folders[0]} and {Folders.Count - 1} more";
    public string Details => string.Join(Environment.NewLine, Folders);

    // Screen readers read this for the list entry.
    public override string ToString() => Label;
}

public partial class MainViewModel : ObservableObject
{
    private const int MaxSourcePreviewCharacters = 20_000_000;
    private static readonly TimeSpan LoadingIconTime = TimeSpan.FromMilliseconds(400);
    private const int MinCharactersPerFile = 1000;
    private const int MaxPartCount = 500;
    private const long MaxCopyCharacters = 20_000_000;
    private const int MaxRememberedProjects = 8;
    private readonly IDirectoryScannerService _scanner;
    private readonly IExportService _exporter;
    private readonly IClipboardService _clipboard;
    private readonly SettingsStore _settings;
    private readonly ExportHistory _history;
    private readonly ILogger<MainViewModel> _logger;
    private readonly Dictionary<string, bool> _rememberedSelection = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _operationCts;
    private CancellationTokenSource? _contentCts;
    private string _lastExportFolder = "";
    private MergedText? _merged;
    private int _nextCopyPart;
    private bool _previewShowsOutput;
    private int _previewedPart;
    private bool _includingAll;
    private long _mergedCharacters;
    private Dictionary<string, (int First, int Last)> _fileParts = [];
    private IReadOnlyList<PartMark> _previewMarks = [];
    private string _previewText = "";
    private int _previewLength;
    private string _previewHint = "";
    private int _loadingTurn;
    private readonly List<FileTreeNode> _markedNodes = [];
    private FileTreeNode? _revealedNode;

    /// <summary>Asks the window to scroll the tree to a row.</summary>
    public event Action<FileTreeNode>? RevealRequested;

    /// <summary>Asks the window to scroll the list of output files to this one.</summary>
    public event Action<OutputFile>? OutputRevealRequested;

    /// <summary>Hands the window the next piece of the text in the preview.</summary>
    public event Action<string>? PreviewExtended;

    /// <summary>Asks the window to scroll the preview to this position.</summary>
    public event Action<int>? PositionRequested;

    private bool _loadingProject;
    private List<string> _folders = [];
    private List<SourceFolder> _sources = [];

    public ObservableCollection<FileTreeNode> Roots { get; } = [];
    public ObservableCollection<RecentProject> RecentProjects { get; } = [];
    public ObservableCollection<FileTypeGroup> FileTypes { get; } = [];

    [ObservableProperty] private string folderSummary = "";
    [ObservableProperty] private string folderList = "";
    [ObservableProperty] private string outputFolder = "";
    [ObservableProperty] private string excludeExtensions = "";
    [ObservableProperty] private string excludeFolders = "";
    [ObservableProperty] private bool useGitIgnore;
    [ObservableProperty] private string searchText = "";
    [ObservableProperty] private string outputBaseName = "";
    [ObservableProperty] private string outputPreviewSummary = "";
    [ObservableProperty] private IReadOnlyList<OutputFile> outputFiles = [];
    [ObservableProperty] private string outputFileCount = "0";
    [ObservableProperty] private string statusMessage = "Choose a project folder to begin.";
    [ObservableProperty] private string resultMessage = "";
    [ObservableProperty] private bool hasResult;
    [ObservableProperty] private bool resultHasWarnings;
    [ObservableProperty] private int maxCharactersPerFile;
    [ObservableProperty] private int partCount;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsSizeLimit), nameof(IsFixedCount))] private ExportMode mode;
    [ObservableProperty] private string partSizeHint = "";
    [ObservableProperty] private bool isMarkdown;
    [ObservableProperty] private bool includeStructure;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsOpening), nameof(IsEmpty))] private bool hasProject;
    [ObservableProperty] private bool hasRecentProjects;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanExport))] private bool isBusy;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsOpening), nameof(IsEmpty))] private bool isScanning;
    [ObservableProperty] private bool isListingFiles;
    [ObservableProperty] private string loadingTitle = "";
    [ObservableProperty] private string loadingDetails = "";
    [ObservableProperty] private double progressValue;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanExport))] private int selectedFiles;
    [ObservableProperty] private long totalCharacters;
    [ObservableProperty] private string estimatedTokens = "0";
    [ObservableProperty] private string totalSize = "0 B";
    [ObservableProperty] private int estimatedOutputFiles;
    [ObservableProperty] private string copyLabel = "Copy";
    // Of every project, since the first export on this computer.
    [ObservableProperty] private ExportTotals exportTotals = new();
    [ObservableProperty] private bool hasNoMatches;

    [ObservableProperty] private FileTreeNode? previewNode;
    /// <summary>Off keeps the text of files and its colors out of memory. Copying and exporting work the same.</summary>
    [ObservableProperty] private bool isPreviewOn;
    [ObservableProperty] private bool hasPreview;
    [ObservableProperty] private string previewTitle = "";
    [ObservableProperty] private string previewDetails = "";
    // The output files that take the source file in the preview; empty while an output file is shown.
    [ObservableProperty] private string previewDestination = "";
    // The code within the content. Set it first: the content brings the colors along.
    [ObservableProperty] private IReadOnlyList<CodeSpan> previewSpans = [];
    // The first piece of the text. PreviewExtended brings the others, because joining them here would copy a long text over and over.
    [ObservableProperty] private string previewContent = "";
    [ObservableProperty] private bool isLoadingPreview;
    [ObservableProperty] private string previewNotice = "";

    /// <summary>The first scan of a project, when there is no tree to show yet.</summary>
    public bool IsOpening => IsScanning && !HasProject;
    public bool IsEmpty => !IsScanning && !HasProject;
    public bool IsSizeLimit => Mode == ExportMode.SizeLimit;
    public bool IsFixedCount => Mode == ExportMode.FixedCount;
    public bool CanExport => !IsBusy && SelectedFiles > 0 && AllOutputFilesIncluded != false;

    /// <summary>True when every output file is ticked, false when none is, otherwise null. Setting it changes them all.</summary>
    public bool? AllOutputFilesIncluded
    {
        get => OutputFiles.All(x => x.IsIncluded) ? true : OutputFiles.Any(x => x.IsIncluded) ? null : false;
        set
        {
            _includingAll = true;
            foreach (var file in OutputFiles) file.IsIncluded = value == true;
            _includingAll = false;
            RefreshIncluded();
        }
    }

    public MainViewModel(IDirectoryScannerService scanner, IExportService exporter, IClipboardService clipboard,
        SettingsStore settings, ExportHistory history, ILogger<MainViewModel> logger)
    {
        _scanner = scanner; _exporter = exporter; _clipboard = clipboard; _settings = settings; _history = history; _logger = logger;
        ExportTotals = history.Totals;
        isPreviewOn = settings.Current.ShowPreview;
        // Before a project is opened, show the choices made for the last one.
        ShowSettings(settings.Current.Projects.FirstOrDefault() ?? new ProjectSettings());
        OutputBaseName = new ProjectSettings().OutputBaseName;
        RefreshRecentProjects();
        RefreshSelectionSummary();
    }

    [RelayCommand]
    private async Task BrowseRootAsync()
    {
        if (PickFolders("Choose one or more project folders") is { } folders) await OpenFoldersAsync(folders);
    }

    [RelayCommand]
    private async Task AddFolderAsync()
    {
        if (PickFolders("Choose one or more folders to add") is { } folders) await AddFoldersAsync(folders);
    }

    private static string[]? PickFolders(string title)
    {
        var dialog = new OpenFolderDialog { Title = title, Multiselect = true };
        return dialog.ShowDialog() == true ? dialog.FolderNames : null;
    }

    /// <summary>Opens folders as a new project, with the choices made for it earlier if there were any.</summary>
    public async Task OpenFoldersAsync(params string[] folders)
    {
        if (IsBusy || !CheckFolders(folders)) return;
        SaveProject();
        Roots.Clear();
        HasProject = false;
        HasResult = false;
        SearchText = "";
        _rememberedSelection.Clear();
        _ = ShowContentAsync(null);
        SetFolders(folders);
        FileTypes.Clear();
        RefreshSelectionSummary();
        if (_settings.Current.Projects.Find(x => SameFolders(x.Folders, _folders)) is { } saved)
        {
            ShowSettings(saved);
            OutputFolder = saved.OutputFolder;
            foreach (var (path, selected) in saved.Selection) _rememberedSelection[path] = selected;
        }
        else
        {
            OutputFolder = Path.Combine(_folders[0], OutputNaming.DefaultFolderName);
            OutputBaseName = new ProjectSettings().OutputBaseName;
        }
        await ScanAsync();
        SaveProject();
    }

    /// <summary>Adds folders to the open project, or opens them when there is none.</summary>
    public async Task AddFoldersAsync(params string[] folders)
    {
        if (!HasProject) { await OpenFoldersAsync(folders); return; }
        if (IsBusy || !CheckFolders(folders)) return;
        await ChangeFoldersAsync([.. _folders, .. folders]);
    }

    [RelayCommand]
    private async Task RemoveFolderAsync(FileTreeNode root)
    {
        if (IsBusy || _folders.Count < 2) return;
        if (PreviewNode is not null && FolderPaths.Contains(root.FullPath, PreviewNode.FullPath)) _ = ShowContentAsync(null);
        await ChangeFoldersAsync(_folders.Where(x => !FolderPaths.Same(x, root.FullPath)));
    }

    private async Task ChangeFoldersAsync(IEnumerable<string> folders)
    {
        var before = _folders;
        SetFolders(folders);
        if (SameFolders(before, _folders)) { StatusMessage = "These folders are already in the project."; return; }
        // The project keeps its place in the recent list instead of leaving a copy for each step.
        _settings.Current.Projects.RemoveAll(x => SameFolders(x.Folders, before));
        await ScanAsync();
        SaveProject();
    }

    private void SetFolders(IEnumerable<string> folders)
    {
        _folders = FolderPaths.WithoutOverlaps(folders);
        _sources = FolderPaths.Label(_folders);
        FolderSummary = string.Join("; ", _folders);
        FolderList = string.Join(Environment.NewLine, _folders);
    }

    private bool CheckFolders(string[] folders)
    {
        if (folders.Length == 0) return false;
        if (Array.Find(folders, x => !Directory.Exists(x)) is not { } wrong) return true;
        StatusMessage = File.Exists(wrong) ? "Drop folders, not files." : $"This folder no longer exists: {wrong}";
        return false;
    }

    [RelayCommand]
    private async Task OpenRecentAsync(RecentProject project)
    {
        if (IsBusy) return;
        if (!CheckFolders([.. project.Folders]))
        {
            _settings.Current.Projects.RemoveAll(x => SameFolders(x.Folders, project.Folders));
            _settings.Save();
            RefreshRecentProjects();
            return;
        }
        await OpenFoldersAsync([.. project.Folders]);
    }

    private void ShowSettings(ProjectSettings project)
    {
        _loadingProject = true;
        ExcludeExtensions = project.ExcludeExtensions;
        ExcludeFolders = project.ExcludeFolders;
        UseGitIgnore = project.UseGitIgnore;
        OutputBaseName = project.OutputBaseName;
        Mode = Enum.IsDefined(project.Mode) ? project.Mode : ExportMode.SingleFile;
        PartCount = project.PartCount;
        MaxCharactersPerFile = project.MaxCharactersPerFile;
        IsMarkdown = project.IsMarkdown;
        IncludeStructure = project.IncludeStructure;
        _loadingProject = false;
    }

    /// <summary>Remembers the choices made for the open project and puts it first in the recent list.</summary>
    public void SaveProject()
    {
        if (!HasProject) return;
        var selection = new Dictionary<string, bool>();
        foreach (var file in Roots.SelectMany(x => x.DescendantFiles()).Where(x => x.CanSelect))
            if (file.IsChecked == true == file.IsSensitive)
                selection[file.FullPath] = file.IsChecked == true;

        var projects = _settings.Current.Projects;
        projects.RemoveAll(x => SameFolders(x.Folders, _folders));
        projects.Insert(0, new ProjectSettings
        {
            Folders = [.. _folders], OutputFolder = OutputFolder, OutputBaseName = OutputBaseName,
            ExcludeExtensions = ExcludeExtensions, ExcludeFolders = ExcludeFolders, UseGitIgnore = UseGitIgnore,
            Mode = Mode, PartCount = PartCount, MaxCharactersPerFile = MaxCharactersPerFile,
            IsMarkdown = IsMarkdown, IncludeStructure = IncludeStructure, Selection = selection
        });
        if (projects.Count > MaxRememberedProjects) projects.RemoveRange(MaxRememberedProjects, projects.Count - MaxRememberedProjects);
        _settings.Save();
        RefreshRecentProjects();
    }

    private void RefreshRecentProjects()
    {
        RecentProjects.Clear();
        foreach (var project in _settings.Current.Projects.Where(x => x.Folders.Count > 0)) RecentProjects.Add(new RecentProject(project.Folders));
        HasRecentProjects = RecentProjects.Count > 0;
    }

    private static bool SameFolders(IReadOnlyList<string> first, IReadOnlyList<string> second) =>
        first.Count == second.Count && first.All(x => second.Any(y => FolderPaths.Same(x, y)));

    [RelayCommand]
    private void BrowseOutput()
    {
        var dialog = new OpenFolderDialog { Title = "Choose output folder" };
        if (dialog.ShowDialog() == true) OutputFolder = dialog.FolderName;
    }

    [RelayCommand]
    private async Task ScanAsync()
    {
        if (IsBusy && !IsScanning) return;
        if (!CheckFolders([.. _folders])) return;

        // A newer scan replaces one that is still running, for example after editing two exclusion boxes.
        _operationCts?.Cancel();
        var cts = _operationCts = new CancellationTokenSource();
        IsBusy = IsScanning = true;
        ShowScanProgress(new ScanProgress(true, 0, 0));
        try
        {
            var baseName = SanitizeFileName(OutputBaseName);
            var outputFolder = OutputFolder;
            var sources = _sources;
            var options = new ScanOptions(ParseExtensions(), ParseList(ExcludeFolders),
                path => sources.Any(x => OutputNaming.IsGenerated(path, x.Path, outputFolder, baseName)), UseGitIgnore);
            var progress = new Progress<ScanProgress>(p => { if (_operationCts == cts) ShowScanProgress(p); });
            var roots = await _scanner.ScanAsync(sources.Select(x => x.Path).ToList(), options, progress, cts.Token);
            if (_operationCts != cts) return;
            foreach (var (root, source) in roots.Zip(sources)) root.Name = source.Label;
            ShowTree(roots);
            StatusMessage = $"Found {roots.Sum(x => x.DescendantFiles().Count()):N0} files.";
        }
        catch (OperationCanceledException) { if (_operationCts == cts) StatusMessage = "Scan cancelled."; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Directory scan failed");
            if (_operationCts == cts) StatusMessage = $"Scan failed: {ex.Message}";
        }
        finally
        {
            if (_operationCts == cts) { IsBusy = IsScanning = IsListingFiles = false; ProgressValue = 0; _operationCts = null; }
            cts.Dispose();
        }
    }

    private void ShowScanProgress(ScanProgress progress)
    {
        IsListingFiles = progress.IsListing;
        ProgressValue = progress.Percent;
        LoadingTitle = progress.IsListing ? "Finding files" : $"{Math.Floor(progress.Percent):0}%";
        LoadingDetails = progress.IsListing ? $"{progress.FilesFound:N0} found" : $"Read {progress.FilesRead:N0} of {progress.FilesFound:N0} files";
        StatusMessage = progress.IsListing ? $"Finding files, {LoadingDetails}" : $"Loading {LoadingTitle}. {LoadingDetails}";
    }

    private void ShowTree(IReadOnlyList<FileTreeNode> roots)
    {
        foreach (var file in Roots.SelectMany(x => x.DescendantFiles()))
            _rememberedSelection[file.FullPath] = file.IsChecked == true;
        // Clearing the filter first restores the folders the user had open.
        foreach (var old in Roots) old.ApplyFilter("");
        var folders = Roots.SelectMany(x => x.DescendantFolders()).ToDictionary(x => x.FullPath, x => x.IsExpanded);

        foreach (var root in roots)
        {
            root.RestoreSelection(path => _rememberedSelection.TryGetValue(path, out var value) ? value : null);
            foreach (var folder in root.DescendantFolders())
                if (folders.TryGetValue(folder.FullPath, out var expanded)) folder.IsExpanded = expanded;
            root.CanRemove = roots.Count > 1;
            root.SelectionChanged += RefreshSelectionSummary;
        }

        Roots.Clear();
        foreach (var root in roots) Roots.Add(root);
        HasProject = true;
        FileTypes.Clear();
        foreach (var group in roots.SelectMany(x => x.DescendantFiles()).Where(FileTypeGroup.Includes)
                     .GroupBy(FileTypeGroup.ExtensionOf).OrderByDescending(x => x.Count()).ThenBy(x => x.Key, StringComparer.Ordinal))
            FileTypes.Add(new FileTypeGroup(group.Key, group.ToList(), SelectFileType));
        ApplyFilter();
        RefreshSelectionSummary();
    }

    [RelayCommand]
    private async Task ExportAsync()
    {
        if (IsBusy || !CheckReady(out var selected)) return;
        if (!CheckIncluded()) return;
        if (string.IsNullOrWhiteSpace(OutputFolder)) { StatusMessage = "Choose an output folder."; return; }

        IsBusy = true; ProgressValue = 0; HasResult = false;
        var cts = _operationCts = new CancellationTokenSource();
        var progress = new Progress<ExportProgress>(p =>
        {
            if (_operationCts != cts) return;
            StatusMessage = p.Message; ProgressValue = p.Percent;
        });
        try
        {
            var settings = CurrentExportSettings();
            var tokens = OutputFiles.Where(x => x.IsIncluded).Sum(x => (long)x.Size.Tokens);
            var result = await _exporter.ExportAsync(selected, settings, LeftOutParts(), progress, cts.Token);
            _history.Add(tokens);
            ExportTotals = _history.Totals;
            _lastExportFolder = settings.OutputFolder;
            ResultMessage = $"Merged {result.ExportedFiles:N0} files into {result.OutputFiles.Count:N0} output file(s), " +
                            $"{result.CharactersWritten:N0} characters.";
            if (result.SkippedFiles > 0)
                ResultMessage += $" {result.SkippedFiles:N0} could not be read:" + Environment.NewLine +
                                 string.Join(Environment.NewLine, result.Warnings.Take(5));
            ResultHasWarnings = result.SkippedFiles > 0;
            HasResult = true;
            StatusMessage = "Export completed.";
            SaveProject();
        }
        catch (OperationCanceledException) { StatusMessage = "Export cancelled."; }
        catch (Exception ex) { _logger.LogError(ex, "Export failed"); StatusMessage = $"Export failed: {ex.Message}"; }
        finally { IsBusy = false; ProgressValue = 0; _operationCts = null; cts.Dispose(); }
    }

    /// <summary>Copies the merged text. With several parts, each use copies the next one.</summary>
    [RelayCommand]
    private async Task CopyAsync()
    {
        if (IsBusy || !CheckReady(out var selected)) return;
        if (!CheckIncluded()) return;
        if (_mergedCharacters > MaxCopyCharacters) { StatusMessage = "This is too large for the clipboard. Use Export instead."; return; }

        // The first copied part always reads the files again, so edits made since the last copy are included.
        await UseMergedPartsAsync("Copy", selected, rebuild: _nextCopyPart == FirstIncludedFrom(0), (merged, skipped) =>
        {
            var parts = merged.Parts;
            var index = FirstIncludedFrom(_nextCopyPart);
            if (index >= parts.Count) { StatusMessage = "The files changed. Press F5 to scan again."; return; }
            var part = parts[index];
            _clipboard.SetText(part);
            StatusMessage = (parts.Count == 1 ? $"Copied {part.Length:N0} characters." : $"Copied part {index + 1} of {parts.Count}, {part.Length:N0} characters.")
                            + (skipped > 0 ? $" {skipped:N0} files could not be read." : " Paste it into your chat.");
            _nextCopyPart = FirstIncludedFrom(index + 1);
            if (_nextCopyPart >= parts.Count) _nextCopyPart = FirstIncludedFrom(0);
            RefreshCopyLabel();
            SaveProject();
        });
    }

    /// <summary>Shows an output file as it would be exported, without writing it.</summary>
    [RelayCommand]
    private async Task PreviewOutputAsync(OutputFile file)
    {
        if (!IsPreviewOn) { StatusMessage = "The preview is off. Turn it on at the top right."; return; }
        if (IsBusy || !CheckReady(out var selected)) return;
        if (_mergedCharacters > MaxCopyCharacters) { StatusMessage = "This is too large to preview. Use Export instead."; return; }
        var index = file.Part - 1;
        var source = PreviewNode?.FullPath;

        await UseMergedPartsAsync("Preview", selected, rebuild: false, (merged, skipped) =>
        {
            var parts = merged.Parts;
            if (index >= parts.Count) { StatusMessage = "The files changed. Press F5 to scan again."; return; }
            // Clicking the same source file again then brings it back.
            if (PreviewNode is not null) PreviewNode.IsSelected = false;
            _ = ShowContentAsync(null);

            var part = parts[index];
            _previewShowsOutput = HasPreview = true;
            PreviewTitle = file.Name;
            _previewedPart = file.Part;
            HighlightOutputFiles();
            PreviewDetails = $"Preview of output file {index + 1:N0} of {parts.Count:N0}, {part.Length:N0} characters";
            // Coming from a source file, open the output at that file.
            var start = source is null ? null : merged.Marks[index].Where(x => x.IsContent && x.Path == source).Select(x => (int?)x.Start).FirstOrDefault();
            PreviewSpans = CodeSpans(merged.Marks[index], part.Length);
            StartPreview(part, "Click in the text to find its file in the tree.", start ?? 0);
            MarkFilesInPreview(merged.Marks[index]);
            StatusMessage = skipped > 0 ? $"{skipped:N0} files could not be read." : $"Previewing {file.Name}.";

            if (start is null) return;
            RevealAt(start.Value);
            PositionRequested?.Invoke(start.Value);
        });
    }

    /// <summary>Shows the first piece of a text, or as much as it takes to include a position.</summary>
    private void StartPreview(string text, string hint = "", int position = 0)
    {
        _previewText = text;
        _previewHint = hint;
        _previewLength = TextPieces.EndOfPiece(text, 0, position);
        PreviewContent = text[.._previewLength];
        RefreshPreviewNotice();
    }

    /// <summary>Shows the next piece of the text in the preview, if there is one.</summary>
    public void ShowMorePreview()
    {
        if (_previewLength >= _previewText.Length) return;
        var start = _previewLength;
        _previewLength = TextPieces.EndOfPiece(_previewText, start);
        PreviewExtended?.Invoke(_previewText[start.._previewLength]);
        RefreshPreviewNotice();
        _ = ShowLoadingIconAsync();
    }

    private void RefreshPreviewNotice() => PreviewNotice = (_previewLength < _previewText.Length
        ? $"Showing {_previewLength:N0} of {_previewText.Length:N0} characters. Scroll down for more. " : "") + _previewHint;

    /// <summary>A piece arrives too fast to notice, so the icon stays a moment. The text does not wait for it.</summary>
    private async Task ShowLoadingIconAsync()
    {
        var turn = ++_loadingTurn;
        IsLoadingPreview = true;
        await Task.Delay(LoadingIconTime);
        if (turn == _loadingTurn) IsLoadingPreview = false;
    }

    /// <summary>Highlights the output file in the preview, or the ones that take the source file in the preview.</summary>
    private void HighlightOutputFiles()
    {
        var (first, last) = _previewShowsOutput ? (_previewedPart, _previewedPart)
            : PreviewNode is not null ? _fileParts.GetValueOrDefault(PreviewNode.FullPath) : default;
        foreach (var file in OutputFiles) file.IsHighlighted = file.Part >= first && file.Part <= last;

        PreviewDestination = PreviewNode is null or { IsBinary: true } ? ""
            : first == 0 ? "Not selected, so it is in no output file."
            : first == last ? $"Goes into {OutputName(first)}."
            : $"Divided over {OutputName(first)} to {OutputName(last)}.";
        if (OutputFiles.FirstOrDefault(x => x.IsHighlighted) is { } shown) OutputRevealRequested?.Invoke(shown);
    }

    private static List<CodeSpan> CodeSpans(IReadOnlyList<PartMark> marks, int length) => marks
        .Zip(marks.Skip(1).Select(x => x.Start).Append(length), (mark, end) => (mark, end))
        .Where(x => x.mark.IsCode && x.mark.Start < length)
        .Select(x => new CodeSpan((int)x.mark.Start, (int)Math.Min(x.end, length), Path.GetFileName(x.mark.Path!))).ToList();

    private void MarkFilesInPreview(IReadOnlyList<PartMark> marks)
    {
        _previewMarks = marks;
        // The folder structure mentions every file, so only blocks that hold content count.
        var paths = marks.Where(x => x.IsContent).Select(x => x.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Roots.SelectMany(x => x.DescendantFiles()).Where(x => paths.Contains(x.FullPath)))
            for (var node = file; node is { IsInPreview: false }; node = node.Parent)
            {
                node.IsInPreview = true;
                _markedNodes.Add(node);
            }
    }

    private void ClearPreviewMarks()
    {
        foreach (var node in _markedNodes) node.IsInPreview = false;
        _markedNodes.Clear();
        _previewMarks = [];
        if (_revealedNode is not null) _revealedNode.IsRevealed = false;
        _revealedNode = null;
    }

    /// <summary>Finds the file or folder that a place in the output preview is about and shows it in the tree.</summary>
    public void RevealAt(int position)
    {
        if (!_previewShowsOutput || position < 0) return;
        var path = _previewMarks.LastOrDefault(x => x.Start <= position).Path;
        if (path is null) return;
        var node = Roots.SelectMany(x => x.DescendantFiles().Concat(x.DescendantFolders()))
            .FirstOrDefault(x => x.FullPath.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (node is null) return;

        if (!node.IsVisible) SearchText = "";
        for (var folder = node.Parent; folder is not null; folder = folder.Parent) folder.IsExpanded = true;
        if (_revealedNode is not null) _revealedNode.IsRevealed = false;
        _revealedNode = node;
        node.IsRevealed = true;
        StatusMessage = node.FullPath;
        RevealRequested?.Invoke(node);
    }

    /// <summary>Runs an action on the merged parts, building them first when there are none for the current choices.</summary>
    private async Task UseMergedPartsAsync(string name, List<FileTreeNode> selected, bool rebuild, Action<MergedText, int> use)
    {
        IsBusy = true; ProgressValue = 0;
        var cts = _operationCts = new CancellationTokenSource();
        var progress = new Progress<ExportProgress>(p =>
        {
            if (_operationCts != cts) return;
            StatusMessage = p.Message; ProgressValue = p.Percent;
        });
        try
        {
            var skipped = 0;
            if (_merged is null || rebuild)
            {
                var settings = CurrentExportSettings();
                var merged = await Task.Run(() => _exporter.BuildAsync(selected, settings, progress, cts.Token), cts.Token);
                _merged = merged;
                _nextCopyPart = 0;
                skipped = merged.Warnings.Count;
            }
            // Reports still on their way must not replace the message set by the action.
            _operationCts = null;
            use(_merged, skipped);
        }
        catch (OperationCanceledException) { StatusMessage = $"{name} cancelled."; }
        catch (Exception ex) { _logger.LogError(ex, "{Operation} failed", name); StatusMessage = $"{name} failed: {ex.Message}"; }
        finally { IsBusy = false; ProgressValue = 0; _operationCts = null; cts.Dispose(); }
    }

    private bool CheckReady(out List<FileTreeNode> selected)
    {
        selected = SelectedNodes();
        if (selected.Count == 0) StatusMessage = "Select at least one file.";
        else if (IsFixedCount && PartCount is (< 2 or > MaxPartCount))
            StatusMessage = $"Number of files must be from 2 to {MaxPartCount}.";
        else if (IsSizeLimit && MaxCharactersPerFile < MinCharactersPerFile)
            StatusMessage = $"Characters per file must be at least {MinCharactersPerFile:N0}.";
        else return true;
        return false;
    }

    private bool CheckIncluded()
    {
        if (AllOutputFilesIncluded != false) return true;
        StatusMessage = "Tick at least one output file.";
        return false;
    }

    private HashSet<int> LeftOutParts() => OutputFiles.Where(x => !x.IsIncluded).Select(x => x.Part).ToHashSet();

    /// <summary>Index of the next ticked output file. Parts that were not foreseen count as ticked.</summary>
    private int FirstIncludedFrom(int index)
    {
        while (index < OutputFiles.Count && !OutputFiles[index].IsIncluded) index++;
        return index;
    }

    private void OnOutputFileChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OutputFile.IsIncluded) && !_includingAll) RefreshIncluded();
    }

    /// <summary>Totals and copying cover the ticked output files only.</summary>
    private void RefreshIncluded()
    {
        var included = OutputFiles.Where(x => x.IsIncluded).ToList();
        TotalCharacters = included.Sum(x => x.Size.Characters);
        var tokens = included.Sum(x => x.Size.Tokens);
        EstimatedTokens = tokens == 0 ? "0" : $"~{tokens:N0}";
        TotalSize = FileTreeNode.FormatSize(included.Sum(x => x.Size.Bytes));
        OutputFileCount = included.Count == OutputFiles.Count ? $"{included.Count:N0}" : $"{included.Count:N0} of {OutputFiles.Count:N0}";
        _nextCopyPart = FirstIncludedFrom(0);
        OnPropertyChanged(nameof(AllOutputFilesIncluded));
        OnPropertyChanged(nameof(CanExport));
        RefreshCopyLabel();
    }

    private void RefreshCopyLabel() => CopyLabel = EstimatedOutputFiles <= 1 && _merged is not { Parts.Count: > 1 }
        ? "Copy"
        : $"Copy part {_nextCopyPart + 1} of {_merged?.Parts.Count ?? EstimatedOutputFiles}";

    private ExportSettings CurrentExportSettings() => new(_sources, OutputFolder, SanitizeFileName(OutputBaseName),
        Mode, MaxCharactersPerFile, PartCount, Format, IncludeStructure);

    [RelayCommand]
    private void Cancel() => _operationCts?.Cancel();

    [RelayCommand]
    private void DismissResult() => HasResult = false;

    [RelayCommand]
    private void OpenOutputFolder()
    {
        try { Process.Start(new ProcessStartInfo(_lastExportFolder) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { _logger.LogWarning(ex, "Cannot open output folder"); StatusMessage = $"Cannot open folder: {ex.Message}"; }
    }

    private void SelectFileType(FileTypeGroup type, bool value)
    {
        foreach (var root in Roots)
            root.SetFilesChecked(value, x => FileTypeGroup.Includes(x) && FileTypeGroup.ExtensionOf(x) == type.Extension);
    }

    [RelayCommand]
    private void SelectAllFileTypes(string value)
    {
        var selected = value == "All";
        foreach (var root in Roots) root.SetFilesChecked(selected, FileTypeGroup.Includes);
    }

    [RelayCommand]
    private void SelectAll() { foreach (var root in Roots) root.SetVisibleFilesChecked(true); }

    [RelayCommand]
    private void ClearSelection() { foreach (var root in Roots) root.SetVisibleFilesChecked(false); }

    [RelayCommand]
    private void ExpandAll() { foreach (var folder in Roots.SelectMany(x => x.DescendantFolders())) folder.IsExpanded = true; }

    [RelayCommand]
    private void CollapseAll()
    {
        foreach (var folder in Roots.SelectMany(x => x.DescendantFolders())) folder.IsExpanded = folder.Parent is null;
    }

    /// <summary>Loads a file into the preview pane; a later call replaces an earlier one.</summary>
    public async Task ShowContentAsync(FileTreeNode? node)
    {
        _contentCts?.Cancel();
        var cts = _contentCts = new CancellationTokenSource();
        PreviewNode = node is { IsDirectory: false } ? node : null;
        ClearPreviewMarks();
        _previewShowsOutput = false;
        HasPreview = PreviewNode is not null;
        PreviewTitle = PreviewNode?.Name ?? "";
        StartPreview("");
        PreviewDetails = "";
        _loadingTurn++;
        IsLoadingPreview = false;
        HighlightOutputFiles();
        if (PreviewNode is null) return;

        if (!IsBusy) StatusMessage = PreviewNode.FullPath;
        PreviewDetails = node!.IsBinary ? node.SizeText : $"{node.SizeText}, {node.CharacterCount:N0} characters";
        if (!IsPreviewOn) return;
        if (node.IsBinary) { PreviewNotice = "Binary file. It cannot be merged as text."; return; }
        IsLoadingPreview = node.CharacterCount > TextPieces.PieceLength;
        try
        {
            var (text, truncated) = await Task.Run(() => ReadStartAsync(node.FullPath, node.CharacterCount, cts.Token), cts.Token);
            if (_contentCts != cts) return;
            PreviewSpans = [new CodeSpan(0, text.Length, node.Name)];
            StartPreview(text, truncated ? $"The preview stops after {MaxSourcePreviewCharacters:N0} characters." : text.Length == 0 ? "This file is empty." : "");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { if (_contentCts == cts) PreviewNotice = $"Cannot read this file: {ex.Message}"; }
        finally { if (_contentCts == cts) IsLoadingPreview = false; }
    }

    private static async Task<(string Text, bool Truncated)> ReadStartAsync(string path, long expected, CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        var text = new StringBuilder((int)Math.Clamp(expected, 0, MaxSourcePreviewCharacters));
        var buffer = new char[64 * 1024];
        int read;
        while (text.Length < MaxSourcePreviewCharacters
               && (read = await reader.ReadBlockAsync(buffer.AsMemory(0, Math.Min(buffer.Length, MaxSourcePreviewCharacters - text.Length)), token)) > 0)
            text.Append(buffer, 0, read);
        return (text.ToString(), reader.Peek() >= 0);
    }

    partial void OnIsPreviewOnChanged(bool value)
    {
        _settings.Current.ShowPreview = value;
        _settings.Save();
        RefreshOutputHint();
        if (!IsBusy) StatusMessage = value ? "The preview is on." : "The preview is off.";
        if (value)
        {
            // Back to what was on show.
            if (_previewShowsOutput && OutputFiles.ElementAtOrDefault(_previewedPart - 1) is { } file) PreviewOutputCommand.Execute(file);
            else _ = ShowContentAsync(PreviewNode);
            return;
        }

        _contentCts?.Cancel();
        _contentCts = null;
        IsLoadingPreview = false;
        ClearPreviewMarks();
        PreviewSpans = [];
        StartPreview("");
        // Copying part by part still needs the merged text until its last part.
        if (_nextCopyPart == FirstIncludedFrom(0)) _merged = null;
        _ = Task.Run(CodeColorizer.Unload);
        MemoryTrimmer.TrimSoon(released: true);
    }

    // Scanning, merging and exporting all end here.
    partial void OnIsBusyChanged(bool value) { if (!value) MemoryTrimmer.TrimSoon(); }

    partial void OnPartCountChanged(int value) => RefreshSelectionSummary();
    partial void OnModeChanged(ExportMode value) => RefreshSelectionSummary();
    partial void OnMaxCharactersPerFileChanged(int value) => RefreshSelectionSummary();
    partial void OnIsMarkdownChanged(bool value) => RefreshSelectionSummary();
    partial void OnIncludeStructureChanged(bool value) => RefreshSelectionSummary();
    partial void OnUseGitIgnoreChanged(bool value) => RescanIfLoaded();
    partial void OnOutputBaseNameChanged(string value) => RefreshSelectionSummary();
    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnExcludeExtensionsChanged(string value) => RescanIfLoaded();
    partial void OnExcludeFoldersChanged(string value) => RescanIfLoaded();

    private void RescanIfLoaded() { if (HasProject && !_loadingProject) _ = ScanAsync(); }

    private void ApplyFilter()
    {
        var anyMatch = false;
        foreach (var root in Roots) anyMatch |= root.ApplyFilter(SearchText);
        HasNoMatches = HasProject && !anyMatch;
    }

    private OutputFormat Format => IsMarkdown ? OutputFormat.Markdown : OutputFormat.Text;

    private List<FileTreeNode> SelectedNodes() =>
        Roots.SelectMany(x => x.DescendantFiles()).Where(x => x.IsChecked == true).ToList();

    private static HashSet<string> ParseList(string value) => value
        .Split([';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private HashSet<string> ParseExtensions() => ParseList(ExcludeExtensions)
        .Select(x => x.StartsWith('.') ? x : "." + x).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private void RefreshSelectionSummary()
    {
        var selected = SelectedNodes();
        SelectedFiles = selected.Count;
        foreach (var type in FileTypes) type.Refresh();
        var estimate = MergeFormat.Estimate(selected, CurrentExportSettings() with
        {
            MaxCharactersPerFile = Math.Max(MinCharactersPerFile, MaxCharactersPerFile),
            PartCount = Math.Clamp(PartCount, 1, MaxPartCount)
        });
        var fileParts = selected.Zip(estimate.FileParts).ToDictionary(x => x.First.FullPath, x => x.Second);
        // The ticks belong to the content, so they hold only while each part keeps the same files.
        var samePlan = estimate.Parts.Count == OutputFiles.Count && fileParts.Count == _fileParts.Count
                       && fileParts.All(x => _fileParts.TryGetValue(x.Key, out var place) && place == x.Value);
        _fileParts = fileParts;
        _mergedCharacters = estimate.Parts.Sum(x => x.Characters);
        EstimatedOutputFiles = estimate.Parts.Count;
        PartSizeHint = EstimatedOutputFiles == 0 ? "" : $"About {_mergedCharacters / EstimatedOutputFiles:N0} characters in each file.";
        _merged = null;
        if (_previewShowsOutput)
        {
            ClearPreviewMarks();
            PreviewDetails = "";
            StartPreview("", "The selection or options changed. Click a name under Output files to preview again.");
        }
        RefreshOutputFilesList(estimate.Parts, samePlan ? LeftOutParts() : []);
    }

    private void RefreshOutputFilesList(IReadOnlyList<TextSize> parts, HashSet<int> leftOut)
    {
        var files = parts.Select((size, index) => new OutputFile(OutputName(index + 1), index + 1, size) { IsIncluded = !leftOut.Contains(index + 1) }).ToList();
        foreach (var file in files) file.PropertyChanged += OnOutputFileChanged;
        OutputFiles = files;
        RefreshIncluded();
        HighlightOutputFiles();
        RefreshOutputHint();
    }

    private void RefreshOutputHint() => OutputPreviewSummary = OutputFiles.Count == 0 ? "Select files to see what will be written."
        : (IsPreviewOn ? "Click one to preview it. " : "") + "Export replaces existing files.";

    private string OutputName(int part) => OutputNaming.FileName(SanitizeFileName(OutputBaseName), Mode, Format, part);

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Where(c => !invalid.Contains(c)).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(clean) ? "MergedCode" : clean;
    }
}
