namespace CodeMergeTool.Models;

public enum ExportMode { SingleFile, MultipleFiles }

public enum OutputFormat { Text, Markdown }

public sealed record ExportSettings(
    string RootFolder,
    string OutputFolder,
    string OutputBaseName,
    ExportMode Mode,
    int MaxCharactersPerFile,
    OutputFormat Format,
    bool IncludeStructure);
