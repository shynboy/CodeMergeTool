using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CodeMergeTool.Models;

public partial class FileTreeNode : ObservableObject
{
    private bool _updating;
    public string Name { get; }
    public string FullPath { get; }
    public bool IsDirectory { get; }
    public long Length { get; }
    public ObservableCollection<FileTreeNode> Children { get; } = [];
    public FileTreeNode? Parent { get; private set; }

    [ObservableProperty] private bool? isChecked = true;
    [ObservableProperty] private bool isVisible = true;

    public FileTreeNode(string name, string fullPath, bool isDirectory, long length = 0)
    {
        Name = name; FullPath = fullPath; IsDirectory = isDirectory; Length = length;
    }

    public void AddChild(FileTreeNode child)
    {
        child.Parent = this;
        Children.Add(child);
    }

    partial void OnIsCheckedChanged(bool? value)
    {
        if (_updating) return;
        if (value.HasValue)
            foreach (var child in Children) child.SetCheckedRecursively(value.Value);
        Parent?.RefreshCheckState();
    }

    private void SetCheckedRecursively(bool value)
    {
        _updating = true;
        IsChecked = value;
        _updating = false;
        foreach (var child in Children) child.SetCheckedRecursively(value);
    }

    private void RefreshCheckState()
    {
        if (Children.Count == 0) return;
        var states = Children.Select(x => x.IsChecked).Distinct().ToArray();
        _updating = true;
        IsChecked = states.Length == 1 ? states[0] : null;
        _updating = false;
        Parent?.RefreshCheckState();
    }

    public IEnumerable<FileTreeNode> DescendantFiles()
    {
        if (!IsDirectory) { yield return this; yield break; }
        foreach (var child in Children)
            foreach (var file in child.DescendantFiles())
                yield return file;
    }

    public bool ApplyFilter(string query)
    {
        bool self = string.IsNullOrWhiteSpace(query) ||
                    Name.Contains(query, StringComparison.OrdinalIgnoreCase);
        bool childMatch = false;
        foreach (var child in Children) childMatch |= child.ApplyFilter(query);
        IsVisible = self || childMatch;
        return IsVisible;
    }
}
