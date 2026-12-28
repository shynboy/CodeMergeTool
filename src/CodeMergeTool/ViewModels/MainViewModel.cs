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

public partial class MainViewModel : ObservableObject
{
    private const int MaxPreviewItems = 100;
    private const int MaxContentPreviewCharacters = 100_000;
    private readonly IDirectoryScannerService _scanner;
    private readonly IExportService _exporter;
    private readonly ILogger<MainViewModel> _logger;
    private readonly Dictionary<string, bool> _rememberedSelection = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _operationCts;
    private CancellationTokenSource? _contentCts;
    private string _lastExportFolder = "";

    public ObservableCollection<FileTreeNode> Roots { get; } = [];
    public ObservableCollection<string> OutputFilePreviews { get; } = [];

    [ObservableProperty] private string rootFolder = "";
    [ObservableProperty] private string outputFolder = "";
    [ObservableProperty] private string excludeExtensions = ".dll;.exe;.pdb;.obj;.cache;.png;.jpg;.zip;.7z";
    [ObservableProperty] private string excludeFolders = "bin;obj;.git;.vs;.idea;node_modules;TestResults";
    [ObservableProperty] private string searchText = "";
    [ObservableProperty] private string outputBaseName = "MergedCode";
    [ObservableProperty] private string outputPreviewSummary = "";
    [ObservableProperty] private string statusMessage = "Choose a project folder to begin.";
    [ObservableProperty] private string resultMessage = "";
    [ObservableProperty] private bool hasResult;
    [ObservableProperty] private bool resultHasWarnings;
    [ObservableProperty] private int maxCharactersPerFile = 20000;
    [ObservableProperty] private bool isMultipleFiles;
    [ObservableProperty] private bool hasProject;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanExport))] private bool isBusy;
    [ObservableProperty] private bool isScanning;
    [ObservableProperty] private double progressValue;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanExport))] private int selectedFiles;
    [ObservableProperty] private long totalCharacters;
    [ObservableProperty] private int estimatedOutputFiles;
    [ObservableProperty] private bool hasNoMatches;

    [ObservableProperty] private FileTreeNode? previewNode;
    [ObservableProperty] private string previewDetails = "";
    [ObservableProperty] private string previewContent = "";
    [ObservableProperty] private string previewNotice = "";

    public bool CanExport => !IsBusy && SelectedFiles > 0;

    public MainViewModel(IDirectoryScannerService scanner, IExportService exporter, ILogger<MainViewModel> logger)
    {
        _scanner = scanner; _exporter = exporter; _logger = logger;
        RefreshSelectionSummary();
    }

    [RelayCommand]
    private async Task BrowseRootAsync()
    {
        var dialog = new OpenFolderDialog { Title = "Choose project folder" };
        if (dialog.ShowDialog() == true) await OpenFolderAsync(dialog.FolderName);
    }

    public async Task OpenFolderAsync(string folder)
    {
        if (IsBusy) return;
        if (!Directory.Exists(folder)) { StatusMessage = "Drop a folder, not a file."; return; }
        Roots.Clear();
        HasProject = false;
        HasResult = false;
        SearchText = "";
        _rememberedSelection.Clear();
        _ = ShowContentAsync(null);
        RootFolder = folder;
        OutputFolder = Path.Combine(folder, OutputNaming.DefaultFolderName);
        await ScanAsync();
    }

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
        if (!Directory.Exists(RootFolder))
        {
            if (RootFolder.Length > 0) StatusMessage = "The project folder no longer exists.";
            return;
        }

        // A newer scan replaces one that is still running, for example after editing two exclusion boxes.
        _operationCts?.Cancel();
        var cts = _operationCts = new CancellationTokenSource();
        IsBusy = IsScanning = true;
        StatusMessage = "Scanning folder...";
        try
        {
            var baseName = SanitizeFileName(OutputBaseName);
            string rootFolder = RootFolder, outputFolder = OutputFolder;
            var options = new ScanOptions(ParseExtensions(), ParseList(ExcludeFolders),
                path => OutputNaming.IsGenerated(path, rootFolder, outputFolder, baseName));
            var root = await _scanner.ScanAsync(rootFolder, options, cts.Token);
            if (_operationCts != cts) return;
            ShowTree(root);
            StatusMessage = $"Found {root.DescendantFiles().Count():N0} files.";
        }
        catch (OperationCanceledException) { if (_operationCts == cts) StatusMessage = "Scan cancelled."; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Directory scan failed");
            if (_operationCts == cts) StatusMessage = $"Scan failed: {ex.Message}";
        }
        finally
        {
            if (_operationCts == cts) { IsBusy = IsScanning = false; _operationCts = null; }
            cts.Dispose();
        }
    }

    private void ShowTree(FileTreeNode root)
    {
        foreach (var file in Roots.SelectMany(x => x.DescendantFiles()))
            _rememberedSelection[file.FullPath] = file.IsChecked == true;
        // Clearing the filter first restores the folders the user had open.
        foreach (var old in Roots) old.ApplyFilter("");
        var folders = Roots.SelectMany(x => x.DescendantFolders()).ToDictionary(x => x.FullPath, x => x.IsExpanded);

        root.RestoreSelection(path => _rememberedSelection.TryGetValue(path, out var value) ? value : null);
        foreach (var folder in root.DescendantFolders())
            if (folders.TryGetValue(folder.FullPath, out var expanded)) folder.IsExpanded = expanded;
        root.SelectionChanged += RefreshSelectionSummary;

        Roots.Clear();
        Roots.Add(root);
        HasProject = true;
        ApplyFilter();
        RefreshSelectionSummary();
    }

    [RelayCommand]
    private async Task ExportAsync()
    {
        if (IsBusy) return;
        var selected = SelectedNodes();
        if (selected.Count == 0) { StatusMessage = "Select at least one file."; return; }
        if (string.IsNullOrWhiteSpace(OutputFolder)) { StatusMessage = "Choose an output folder."; return; }
        if (IsMultipleFiles && MaxCharactersPerFile < 100) { StatusMessage = "Maximum characters must be at least 100."; return; }

        IsBusy = true; ProgressValue = 0; HasResult = false;
        var cts = _operationCts = new CancellationTokenSource();
        var progress = new Progress<ExportProgress>(p =>
        {
            if (_operationCts != cts) return;
            StatusMessage = p.Message; ProgressValue = p.Percent;
        });
        try
        {
            var settings = new ExportSettings(OutputFolder, SanitizeFileName(OutputBaseName),
                Mode, MaxCharactersPerFile, ParseExtensions());
            var result = await _exporter.ExportAsync(selected, settings, progress, cts.Token);
            _lastExportFolder = settings.OutputFolder;
            ResultMessage = $"Merged {result.ExportedFiles:N0} files into {result.OutputFiles.Count:N0} output file(s), " +
                            $"{result.CharactersWritten:N0} characters.";
            if (result.SkippedFiles > 0)
                ResultMessage += $" {result.SkippedFiles:N0} could not be read:" + Environment.NewLine +
                                 string.Join(Environment.NewLine, result.Warnings.Take(5));
            ResultHasWarnings = result.SkippedFiles > 0;
            HasResult = true;
            StatusMessage = "Export completed.";
        }
        catch (OperationCanceledException) { StatusMessage = "Export cancelled."; }
        catch (Exception ex) { _logger.LogError(ex, "Export failed"); StatusMessage = $"Export failed: {ex.Message}"; }
        finally { IsBusy = false; ProgressValue = 0; _operationCts = null; cts.Dispose(); }
    }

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

    /// <summary>Loads the start of a file into the preview pane; a later call replaces an earlier one.</summary>
    public async Task ShowContentAsync(FileTreeNode? node)
    {
        _contentCts?.Cancel();
        var cts = _contentCts = new CancellationTokenSource();
        PreviewNode = node is { IsDirectory: false } ? node : null;
        PreviewContent = PreviewNotice = PreviewDetails = "";
        if (PreviewNode is null) return;

        PreviewDetails = node!.IsBinary ? node.SizeText : $"{node.SizeText}, {node.CharacterCount:N0} characters";
        if (node.IsBinary) { PreviewNotice = "Binary file. It cannot be merged as text."; return; }
        try
        {
            var (text, truncated) = await Task.Run(() => ReadStartAsync(node.FullPath, cts.Token), cts.Token);
            if (_contentCts != cts) return;
            PreviewContent = text;
            PreviewNotice = truncated ? $"Showing the first {MaxContentPreviewCharacters:N0} characters."
                : text.Length == 0 ? "This file is empty." : "";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { if (_contentCts == cts) PreviewNotice = $"Cannot read this file: {ex.Message}"; }
    }

    private static async Task<(string Text, bool Truncated)> ReadStartAsync(string path, CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        var buffer = new char[MaxContentPreviewCharacters];
        var read = await reader.ReadBlockAsync(buffer.AsMemory(), token);
        return (new string(buffer, 0, read), reader.Peek() >= 0);
    }

    partial void OnIsMultipleFilesChanged(bool value) => RefreshSelectionSummary();
    partial void OnMaxCharactersPerFileChanged(int value) => RefreshSelectionSummary();
    partial void OnOutputBaseNameChanged(string value) => RefreshOutputFilesList();
    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnExcludeExtensionsChanged(string value) => RescanIfLoaded();
    partial void OnExcludeFoldersChanged(string value) => RescanIfLoaded();

    private void RescanIfLoaded() { if (HasProject) _ = ScanAsync(); }

    private void ApplyFilter()
    {
        var anyMatch = false;
        foreach (var root in Roots) anyMatch |= root.ApplyFilter(SearchText);
        HasNoMatches = HasProject && !anyMatch;
    }

    private ExportMode Mode => IsMultipleFiles ? ExportMode.MultipleFiles : ExportMode.SingleFile;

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
        TotalCharacters = selected.Sum(ExportService.OutputLength);
        EstimatedOutputFiles = selected.Count == 0
            ? 0
            : IsMultipleFiles
                ? (int)Math.Min(int.MaxValue, Math.Ceiling(TotalCharacters / (double)Math.Max(1, MaxCharactersPerFile)))
                : 1;
        RefreshOutputFilesList();
    }

    private void RefreshOutputFilesList()
    {
        var baseName = SanitizeFileName(OutputBaseName);
        OutputFilePreviews.Clear();
        for (var part = 1; part <= Math.Min(EstimatedOutputFiles, MaxPreviewItems); part++)
            OutputFilePreviews.Add(OutputNaming.FileName(baseName, Mode, part));

        OutputPreviewSummary = EstimatedOutputFiles == 0
            ? "Select files to see what will be written."
            : EstimatedOutputFiles > MaxPreviewItems
                ? $"First {MaxPreviewItems} of {EstimatedOutputFiles:N0} files. Existing files with these names are replaced."
                : "Existing files with these names are replaced.";
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Where(c => !invalid.Contains(c)).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(clean) ? "MergedCode" : clean;
    }
}
