using System.IO;
using CodeMergeTool.Models;
using Microsoft.Extensions.Logging;

namespace CodeMergeTool.Services;

public sealed class DirectoryScannerService(ILogger<DirectoryScannerService> logger) : IDirectoryScannerService
{
    public Task<FileTreeNode> ScanAsync(string rootPath, IReadOnlySet<string> excludedExtensions, IReadOnlySet<string> excludedFolderNames,
        IProgress<double>? progress, CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            var root = new DirectoryInfo(rootPath);
            var rootNode = new FileTreeNode(root.Name, root.FullName, true);
            var visited = 0;
            ScanDirectory(root, rootNode, excludedExtensions, excludedFolderNames, cancellationToken, ref visited);
            progress?.Report(100);
            return rootNode;
        }, cancellationToken);
    }

    private void ScanDirectory(DirectoryInfo directory, FileTreeNode parent,
        IReadOnlySet<string> excluded, IReadOnlySet<string> excludedFolderNames, CancellationToken token, ref int visited)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            foreach (var file in directory.EnumerateFiles())
            {
                token.ThrowIfCancellationRequested();
                visited++;
                if (excluded.Contains(file.Extension)) continue;
                try { parent.AddChild(new FileTreeNode(file.Name, file.FullName, false, file.Length)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { logger.LogWarning(ex, "Cannot inspect file {Path}", file.FullName); }
            }

            foreach (var subDirectory in directory.EnumerateDirectories())
            {
                token.ThrowIfCancellationRequested();
                if (excludedFolderNames.Contains(subDirectory.Name)) continue;

                var node = new FileTreeNode(subDirectory.Name, subDirectory.FullName, true);
                parent.AddChild(node);
                try { ScanDirectory(subDirectory, node, excluded, excludedFolderNames, token, ref visited); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { logger.LogWarning(ex, "Cannot scan directory {Path}", subDirectory.FullName); }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { logger.LogWarning(ex, "Cannot enumerate directory {Path}", directory.FullName); }
    }
}