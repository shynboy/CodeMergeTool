using System.IO;
using CodeMergeTool.Models;
using Microsoft.Extensions.Logging;

namespace CodeMergeTool.Services;

public sealed class DirectoryScannerService(ILogger<DirectoryScannerService> logger) : IDirectoryScannerService
{
    public Task<FileTreeNode> ScanAsync(string rootPath, ScanOptions options, CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            var root = new DirectoryInfo(rootPath);
            var rootNode = new FileTreeNode(root.Name, root.FullName, true) { IsExpanded = true };
            ScanDirectory(root, rootNode, options, options.UseGitIgnore ? GitIgnore.ForRoot(root.FullName) : null, cancellationToken);
            InspectFiles(rootNode, cancellationToken);
            rootNode.RestoreSelection(_ => null);
            return rootNode;
        }, cancellationToken);
    }

    private void ScanDirectory(DirectoryInfo directory, FileTreeNode parent, ScanOptions options,
        GitIgnore? gitIgnore, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            foreach (var file in directory.EnumerateFiles())
            {
                token.ThrowIfCancellationRequested();
                if (options.ExcludedExtensions.Contains(file.Extension)) continue;
                if (options.IsGeneratedOutput?.Invoke(file.FullName) == true) continue;
                if (gitIgnore?.IsIgnored(file.FullName, isFolder: false) == true) continue;
                try
                {
                    parent.AddChild(new FileTreeNode(file.Name, file.FullName, false, file.Length)
                    {
                        IsSensitive = FileInspector.IsSensitive(file.Name)
                    });
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { logger.LogWarning(ex, "Cannot inspect file {Path}", file.FullName); }
            }

            foreach (var subDirectory in directory.EnumerateDirectories())
            {
                token.ThrowIfCancellationRequested();
                if (options.ExcludedFolderNames.Contains(subDirectory.Name)) continue;
                if (options.IsGeneratedOutput?.Invoke(subDirectory.FullName) == true) continue;
                if (gitIgnore?.IsIgnored(subDirectory.FullName, isFolder: true) == true) continue;

                var node = new FileTreeNode(subDirectory.Name, subDirectory.FullName, true);
                ScanDirectory(subDirectory, node, options, gitIgnore?.Enter(subDirectory.FullName), token);
                if (node.Children.Count > 0) parent.AddChild(node);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { logger.LogWarning(ex, "Cannot enumerate directory {Path}", directory.FullName); }
    }

    private void InspectFiles(FileTreeNode root, CancellationToken token)
    {
        Parallel.ForEach(root.DescendantFiles(), new ParallelOptions
        {
            CancellationToken = token,
            MaxDegreeOfParallelism = Environment.ProcessorCount
        }, file =>
        {
            try
            {
                var facts = FileInspector.Inspect(file.FullPath, token);
                file.IsBinary = facts.IsBinary;
                file.CharacterCount = facts.Characters;
                file.NonAsciiCount = facts.NonAsciiCharacters;
                file.BacktickRun = facts.BacktickRun;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { logger.LogWarning(ex, "Cannot read file {Path}", file.FullPath); }
        });
    }
}
