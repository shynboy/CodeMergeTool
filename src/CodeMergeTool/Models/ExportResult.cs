namespace CodeMergeTool.Models;

public sealed record ExportResult(
    IReadOnlyList<string> OutputFiles,
    int ExportedFiles,
    int SkippedFiles,
    long CharactersWritten,
    IReadOnlyList<string> Warnings);
