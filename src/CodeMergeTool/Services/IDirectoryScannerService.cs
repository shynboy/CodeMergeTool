using CodeMergeTool.Models;

namespace CodeMergeTool.Services;

public interface IDirectoryScannerService
{
    /// <summary>Lists every folder first and then reads the files, so that progress covers all folders together.</summary>
    Task<IReadOnlyList<FileTreeNode>> ScanAsync(IReadOnlyList<string> rootPaths, ScanOptions options,
        IProgress<ScanProgress>? progress, CancellationToken cancellationToken);
}

/// <param name="IsListing">True while files are still being found, when no percentage can be given.</param>
public sealed record ScanProgress(bool IsListing, int FilesFound, int FilesRead)
{
    public double Percent => FilesFound == 0 ? 0 : FilesRead * 100d / FilesFound;
}
