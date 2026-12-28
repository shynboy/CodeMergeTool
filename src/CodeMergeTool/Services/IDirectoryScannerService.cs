using CodeMergeTool.Models;

namespace CodeMergeTool.Services;

public interface IDirectoryScannerService
{
    Task<FileTreeNode> ScanAsync(string rootPath, IReadOnlySet<string> excludedExtensions, IReadOnlySet<string> excludedFolderNames,
        IProgress<double>? progress, CancellationToken cancellationToken);
}
