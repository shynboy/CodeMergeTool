using CommunityToolkit.Mvvm.ComponentModel;

namespace CodeMergeTool.Models;

/// <summary>All selectable files with one extension. Sensitive files are left out and stay a choice of their own.</summary>
public sealed class FileTypeGroup(string extension, IReadOnlyList<FileTreeNode> files, Action<FileTypeGroup, bool> select) : ObservableObject
{
    private bool? _isChecked;

    public string Extension { get; } = extension;
    public string Label => Extension.Length == 0 ? "No extension" : Extension;
    public int Count => files.Count;

    /// <summary>Null when only some of the files are selected.</summary>
    public bool? IsChecked
    {
        get => _isChecked;
        set { if (value.HasValue && value != _isChecked) select(this, value.Value); }
    }

    public void Refresh()
    {
        var selected = files.Count(x => x.IsChecked == true);
        SetProperty(ref _isChecked, selected == 0 ? false : selected == files.Count ? true : null, nameof(IsChecked));
    }

    public static string ExtensionOf(FileTreeNode file) => System.IO.Path.GetExtension(file.Name).ToLowerInvariant();

    public static bool Includes(FileTreeNode file) => file.CanSelect && !file.IsSensitive;
}
