using CodeMergeTool.Models;

namespace CodeMergeTool.Services;

public interface IDirectoryScannerService
{
    Task<FileTreeNode> ScanAsync(string rootPath, ScanOptions options, CancellationToken cancellationToken);
}
