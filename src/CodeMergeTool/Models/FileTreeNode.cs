using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CodeMergeTool.Models;

public partial class FileTreeNode : ObservableObject
{
    private bool _updating;
    private bool? _expandedBeforeFilter;
    private long? _folderTokens;

    /// <summary>File or folder name. A project folder gets another label when two share a name.</summary>
    public string Name { get; set; }
    public string FullPath { get; }
    public bool IsDirectory { get; }
    public long Length { get; }

    /// <summary>Decoded length of a text file, which differs from <see cref="Length"/> for non-ASCII text.</summary>
    public long CharacterCount { get; set; }

    public long NonAsciiCount { get; set; }
    /// <summary>Bytes that the text takes as UTF-8 beyond one for each character.</summary>
    public long ExtraBytes { get; set; }

    public int BacktickRun { get; set; }

    /// <summary>Binary files are listed but can never be selected.</summary>
    public bool IsBinary { get; set; }

    /// <summary>Files that usually hold secrets start unselected and are skipped by bulk selection.</summary>
    public bool IsSensitive { get; init; }

    public ObservableCollection<FileTreeNode> Children { get; } = [];
    public FileTreeNode? Parent { get; private set; }
    public bool CanSelect => IsDirectory ? Children.Any(x => x.CanSelect) : !IsBinary;

    /// <summary>Estimated tokens of a text file, or of every text file in a folder. Read it once the scan is complete.</summary>
    public long Tokens => !IsDirectory
        ? IsBinary ? 0 : TokenEstimate.From(CharacterCount, NonAsciiCount)
        : _folderTokens ??= Children.Sum(x => x.Tokens);
    public string TokenText => CanSelect ? TokenEstimate.Shorten(Tokens) : "";
    public string Details => FullPath + Environment.NewLine + (IsDirectory
        ? $"About {Tokens:N0} tokens in all text files inside"
        : IsBinary ? SizeText : $"About {Tokens:N0} tokens, {SizeText}");
    public string SizeText => IsDirectory ? "" : FormatSize(Length);
    public string Badge => IsBinary ? "binary" : IsSensitive ? "sensitive" : "";

    [ObservableProperty] private bool? isChecked = true;
    [ObservableProperty] private bool isVisible = true;
    [ObservableProperty] private bool isExpanded;
    [ObservableProperty] private bool isSelected;

    /// <summary>True when the output file on show contains this file, or something in this folder.</summary>
    [ObservableProperty] private bool isInPreview;

    /// <summary>True for the row that matches the place clicked in the preview.</summary>
    [ObservableProperty] private bool isRevealed;

    /// <summary>True for a project folder that can be taken out because others remain.</summary>
    [ObservableProperty] private bool canRemove;

    /// <summary>Raised on the root node once per selection change, however many files it affected.</summary>
    public event Action? SelectionChanged;

    public FileTreeNode(string name, string fullPath, bool isDirectory, long length = 0)
    {
        Name = name; FullPath = fullPath; IsDirectory = isDirectory; Length = length; CharacterCount = length;
    }

    public void AddChild(FileTreeNode child)
    {
        child.Parent = this;
        Children.Add(child);
    }

    partial void OnIsCheckedChanged(bool? value)
    {
        if (_updating) return;
        if (value.HasValue && IsDirectory) SetCheckedRecursively(value.Value, _ => true);
        Parent?.RefreshCheckStateUpwards();
        NotifySelectionChanged();
    }

    /// <summary>Selects or clears every file that matches the current filter.</summary>
    public void SetVisibleFilesChecked(bool value) => SetFilesChecked(value, x => x.IsVisible);

    /// <summary>Selects or clears the files that match, except that files which may hold secrets are never selected.</summary>
    public void SetFilesChecked(bool value, Func<FileTreeNode, bool> matches)
    {
        SetCheckedRecursively(value, matches);
        Parent?.RefreshCheckStateUpwards();
        NotifySelectionChanged();
    }

    /// <summary>Applies remembered choices; files without one get their default state.</summary>
    public void RestoreSelection(Func<string, bool?> remembered)
    {
        if (IsDirectory)
        {
            foreach (var child in Children) child.RestoreSelection(remembered);
            RefreshCheckState();
        }
        else
        {
            SetCheckedSilently(!IsBinary && (remembered(FullPath) ?? !IsSensitive));
        }
    }

    private void SetCheckedRecursively(bool value, Func<FileTreeNode, bool> matches)
    {
        if (IsDirectory)
        {
            foreach (var child in Children) child.SetCheckedRecursively(value, matches);
            RefreshCheckState();
            return;
        }
        if (!matches(this)) return;
        if (value && (IsBinary || IsSensitive)) return;
        SetCheckedSilently(value);
    }

    private void SetCheckedSilently(bool? value)
    {
        _updating = true;
        IsChecked = value;
        _updating = false;
    }

    private void RefreshCheckState()
    {
        var states = Children.Where(x => x.CanSelect).Select(x => x.IsChecked).Distinct().Take(2).ToArray();
        SetCheckedSilently(states.Length switch { 0 => false, 1 => states[0], _ => null });
    }

    private void RefreshCheckStateUpwards()
    {
        RefreshCheckState();
        Parent?.RefreshCheckStateUpwards();
    }

    private void NotifySelectionChanged()
    {
        var root = this;
        while (root.Parent is not null) root = root.Parent;
        root.SelectionChanged?.Invoke();
    }

    public IEnumerable<FileTreeNode> DescendantFiles()
    {
        if (!IsDirectory) { yield return this; yield break; }
        foreach (var child in Children)
            foreach (var file in child.DescendantFiles())
                yield return file;
    }

    public IEnumerable<FileTreeNode> DescendantFolders()
    {
        if (!IsDirectory) yield break;
        yield return this;
        foreach (var child in Children)
            foreach (var folder in child.DescendantFolders())
                yield return folder;
    }

    /// <summary>
    /// Shows nodes whose name matches, their ancestors, and everything inside a matching folder.
    /// Folders are opened to reveal matches and return to their earlier state when the filter is cleared.
    /// </summary>
    public bool ApplyFilter(string query, bool insideMatch = false)
    {
        var hasQuery = !string.IsNullOrWhiteSpace(query);
        // The root is the project itself, so matching its name would show everything.
        var self = !hasQuery || insideMatch ||
                   ((Parent is not null || !IsDirectory) && Name.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase));
        var childMatch = false;
        foreach (var child in Children) childMatch |= child.ApplyFilter(query, self && hasQuery);
        IsVisible = self || childMatch;

        if (!IsDirectory) return IsVisible;
        if (hasQuery)
        {
            _expandedBeforeFilter ??= IsExpanded;
            IsExpanded = childMatch && !self || _expandedBeforeFilter.Value;
        }
        else if (_expandedBeforeFilter is { } earlier)
        {
            IsExpanded = earlier;
            _expandedBeforeFilter = null;
        }
        return IsVisible;
    }

    public static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024d:0.#} KB",
        _ => $"{bytes / (1024d * 1024):0.#} MB"
    };
}
