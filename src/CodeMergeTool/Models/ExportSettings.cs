namespace CodeMergeTool.Models;

public enum ExportMode { SingleFile, MultipleFiles }

public sealed record ExportSettings(
    string OutputFolder,
    string OutputBaseName,
    ExportMode Mode,
    int MaxCharactersPerFile,
    IReadOnlySet<string> ExcludedExtensions);
