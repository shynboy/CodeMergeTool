namespace CodeMergeTool.Models;

/// <param name="IsGeneratedOutput">Tells whether a file or folder path was written by an earlier export.</param>
public sealed record ScanOptions(
    IReadOnlySet<string> ExcludedExtensions,
    IReadOnlySet<string> ExcludedFolderNames,
    Func<string, bool>? IsGeneratedOutput = null,
    bool UseGitIgnore = false);
