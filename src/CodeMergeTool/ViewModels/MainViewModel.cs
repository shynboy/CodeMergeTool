using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Windows;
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
    private readonly IDirectoryScannerService _scanner;
    private readonly IExportService _exporter;
    private readonly ILogger<MainViewModel> _logger;
    private CancellationTokenSource? _operationCts;

    public ObservableCollection<FileTreeNode> Roots { get; } = [];
    public ObservableCollection<string> OutputFilePreviews { get; } = [];

    [ObservableProperty] private string rootFolder = "";
    [ObservableProperty] private string outputFolder = "";
    [ObservableProperty] private string excludeExtensions = ".dll;.exe;.pdb;.obj;.cache;.png;.jpg;.zip;.7z";
    [ObservableProperty] private string excludeFolders = "bin;obj;.git;.vs;.idea;node_modules;TestResults";
    [ObservableProperty] private string searchText = "";
    [ObservableProperty] private string outputBaseName = "MergedCode";
    [ObservableProperty] private string outputNamePreview = "MergedCode.txt";
    [ObservableProperty] private string outputPreviewSummary = "No output files to preview.";
    [ObservableProperty] private string statusMessage = "Choose a working folder to begin.";
    [ObservableProperty] private string summaryMessage = "";
    [ObservableProperty] private int maxCharactersPerFile = 20000;
    [ObservableProperty] private bool isMultipleFiles;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private double progressValue;
    [ObservableProperty] private int selectedFiles;
    [ObservableProperty] private long totalCharacters;
    [ObservableProperty] private int estimatedOutputFiles;

    public MainViewModel(IDirectoryScannerService scanner, IExportService exporter, ILogger<MainViewModel> logger)
    {
        _scanner = scanner; _exporter = exporter; _logger = logger;
    }

    [RelayCommand]
    private async Task BrowseRootAsync()
    {
        var dialog = new OpenFolderDialog { Title = "Select working folder" };
        if (dialog.ShowDialog() != true) return;
        RootFolder = dialog.FolderName;
        OutputFolder = Path.Combine(RootFolder, "CodeMergeOutput");
        await ScanAsync();
    }

    [RelayCommand]
    private void BrowseOutput()
    {
        var dialog = new OpenFolderDialog { Title = "Select output folder" };
        if (dialog.ShowDialog() == true) OutputFolder = dialog.FolderName;
    }

    [RelayCommand]
    private async Task ScanAsync()
    {
        if (!Directory.Exists(RootFolder)) return;
        IsBusy = true; StatusMessage = "Scanning directory...";
        _operationCts = new CancellationTokenSource();
        try
        {
            Roots.Clear();
            var root = await _scanner.ScanAsync(RootFolder, ParseExtensions(), ParseFolderNames(), null, _operationCts.Token);
            Roots.Add(root);
            SubscribeTree(root);
            RefreshPreview();
            StatusMessage = $"Scan complete: {root.DescendantFiles().Count()} visible files.";
        }
        catch (OperationCanceledException) { StatusMessage = "Scan cancelled."; }
        catch (Exception ex) { _logger.LogError(ex, "Directory scan failed"); StatusMessage = ex.Message; }
        finally { IsBusy = false; _operationCts.Dispose(); _operationCts = null; }
    }

    [RelayCommand]
    private async Task ExportAsync()
    {
        var selected = Roots.SelectMany(x => x.DescendantFiles())
            .Where(x => x.IsChecked == true && !ParseExtensions().Contains(Path.GetExtension(x.FullPath)))
            .ToList();
        if (selected.Count == 0) { StatusMessage = "Select at least one file."; return; }
        if (string.IsNullOrWhiteSpace(OutputFolder)) { StatusMessage = "Choose an output folder."; return; }
        if (IsMultipleFiles && MaxCharactersPerFile < 100) { StatusMessage = "Maximum characters must be at least 100."; return; }

        IsBusy = true; ProgressValue = 0; SummaryMessage = "";
        _operationCts = new CancellationTokenSource();
        var progress = new Progress<ExportProgress>(p => { StatusMessage = p.Message; ProgressValue = p.Percent; });
        try
        {
            var settings = new ExportSettings(OutputFolder, SanitizeFileName(OutputBaseName),
                IsMultipleFiles ? ExportMode.MultipleFiles : ExportMode.SingleFile,
                MaxCharactersPerFile, ParseExtensions());
            var result = await _exporter.ExportAsync(selected, settings, progress, _operationCts.Token);
            SummaryMessage = $"Completed. {result.ExportedFiles} files exported, {result.SkippedFiles} skipped, " +
                             $"{result.CharactersWritten:N0} characters written, {result.OutputFiles.Count} output file(s).";
            if (result.Warnings.Count > 0) SummaryMessage += Environment.NewLine + string.Join(Environment.NewLine, result.Warnings.Take(10));
            StatusMessage = "Export completed.";
            MessageBox.Show(SummaryMessage, "Code Merge Tool", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (OperationCanceledException) { StatusMessage = "Export cancelled."; }
        catch (Exception ex) { _logger.LogError(ex, "Export failed"); StatusMessage = $"Export failed: {ex.Message}"; }
        finally { IsBusy = false; _operationCts.Dispose(); _operationCts = null; }
    }

    [RelayCommand]
    private void Cancel() => _operationCts?.Cancel();

    partial void OnIsMultipleFilesChanged(bool value)
    {
        RefreshPreview();
        RefreshOutputNamePreview();
    }

    partial void OnMaxCharactersPerFileChanged(int value) => RefreshPreview();

    partial void OnOutputBaseNameChanged(string value) => RefreshOutputNamePreview();

    private void SubscribeTree(FileTreeNode node)
    {
        node.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(FileTreeNode.IsChecked)) RefreshPreview();
        };
        foreach (var child in node.Children) SubscribeTree(child);
    }

    partial void OnSearchTextChanged(string value)
    {
        foreach (var root in Roots) root.ApplyFilter(value);
    }

    partial void OnExcludeExtensionsChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(RootFolder) && Roots.Count > 0) _ = ScanAsync();
    }

    partial void OnExcludeFoldersChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(RootFolder) && Roots.Count > 0) _ = ScanAsync();
    }

    private HashSet<string> ParseFolderNames() => ExcludeFolders
        .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Where(x => !string.IsNullOrWhiteSpace(x))
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private HashSet<string> ParseExtensions() => ExcludeExtensions.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(x => x.StartsWith('.') ? x : "." + x).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private void RefreshPreview()
    {
        var selected = Roots.SelectMany(x => x.DescendantFiles()).Where(x => x.IsChecked == true).ToList();
        SelectedFiles = selected.Count;
        TotalCharacters = selected.Sum(x => x.Length);
        EstimatedOutputFiles = selected.Count == 0
            ? 0
            : IsMultipleFiles
                ? Math.Max(1, (int)Math.Ceiling(TotalCharacters / (double)Math.Max(1, MaxCharactersPerFile)))
                : 1;

        RefreshOutputNamePreview();
    }

    private void RefreshOutputNamePreview()
    {
        var baseName = SanitizeFileName(OutputBaseName);
        OutputNamePreview = IsMultipleFiles
            ? EstimatedOutputFiles > 1
                ? $"{baseName}_001.txt ... {baseName}_{EstimatedOutputFiles:000}.txt"
                : $"{baseName}_001.txt"
            : $"{baseName}.txt";

        RefreshOutputFilesList(baseName);
    }

    private void RefreshOutputFilesList(string baseName)
    {
        OutputFilePreviews.Clear();

        if (EstimatedOutputFiles == 0)
        {
            OutputPreviewSummary = "Select files to see the output file list.";
            return;
        }

        var visibleCount = Math.Min(EstimatedOutputFiles, MaxPreviewItems);
        for (var index = 1; index <= visibleCount; index++)
        {
            var fileName = IsMultipleFiles
                ? $"{baseName}_{index:000}.txt"
                : $"{baseName}.txt";
            OutputFilePreviews.Add(fileName);
        }

        OutputPreviewSummary = EstimatedOutputFiles > MaxPreviewItems
            ? $"Showing the first {MaxPreviewItems} of {EstimatedOutputFiles:N0} estimated output files."
            : $"{EstimatedOutputFiles:N0} estimated output file(s).";
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Where(c => !invalid.Contains(c)).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(clean) ? "MergedCode" : clean;
    }
}