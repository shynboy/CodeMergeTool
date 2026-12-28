namespace CodeMergeTool.Models;

public enum ExportMode { SingleFile, MultipleFiles }

public enum OutputFormat { Text, Markdown }

/// <param name="Label">Name that starts the paths of this folder when several are merged.</param>
public sealed record SourceFolder(string Path, string Label);

public sealed record ExportSettings(
    IReadOnlyList<SourceFolder> Sources,
    string OutputFolder,
    string OutputBaseName,
    ExportMode Mode,
    int MaxCharactersPerFile,
    OutputFormat Format,
    bool IncludeStructure);
