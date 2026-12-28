using CodeMergeTool.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CodeMergeTool.Models;

/// <summary>A file that an export will write.</summary>
public sealed partial class OutputFile(string name, int part, TextSize size) : ObservableObject
{
    /// <summary>False when the user leaves this file out of the export.</summary>
    [ObservableProperty] private bool isIncluded = true;

    /// <summary>True while the preview shows this file, or a source file whose content goes into it.</summary>
    [ObservableProperty] private bool isHighlighted;

    public string Name { get; } = name;
    public int Part { get; } = part;
    public TextSize Size { get; } = size;
    public string TokenText => TokenEstimate.Shorten(Size.Tokens);
    public string SizeText => FileTreeNode.FormatSize(Size.Bytes);
    public string Details => $"{Name}\nAbout {Size.Tokens:N0} tokens, {Size.Characters:N0} characters, {SizeText}\nClick to preview this file without writing it";

    // Screen readers read this for the list entry.
    public override string ToString() => Name;
}
