using System.Diagnostics;
using System.IO;
using CodeMergeTool.Models;
using Microsoft.Extensions.Logging;

namespace CodeMergeTool.Services;

public sealed class DirectoryScannerService(ILogger<DirectoryScannerService> logger) : IDirectoryScannerService
{
    private static readonly TimeSpan ReportInterval = TimeSpan.FromMilliseconds(50);

    public Task<IReadOnlyList<FileTreeNode>> ScanAsync(IReadOnlyList<string> rootPaths, ScanOptions options,
        IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        return Task.Run<IReadOnlyList<FileTreeNode>>(() =>
        {
            var reporter = new Reporter(progress);
            var roots = new List<FileTreeNode>();
            foreach (var path in rootPaths)
            {
                var root = new DirectoryInfo(path);
                var rootNode = new FileTreeNode(root.Name, root.FullName, true) { IsExpanded = true };
                ScanDirectory(root, rootNode, options, options.UseGitIgnore ? GitIgnore.ForRoot(root.FullName) : null, reporter, cancellationToken);
                roots.Add(rootNode);
            }
            InspectFiles(roots.SelectMany(x => x.DescendantFiles()).ToList(), reporter, cancellationToken);
            foreach (var root in roots) root.RestoreSelection(_ => null);
            return roots;
        }, cancellationToken);
    }

    /// <summary>Counts files and passes on a few reports a second, so that the window is not flooded.</summary>
    private sealed class Reporter(IProgress<ScanProgress>? progress)
    {
        private long _lastReport = Stopwatch.GetTimestamp();
        private int _found;
        private int _read;

        public void FileFound() { _found++; Report(isListing: true); }

        public void StartReading(int total) { _found = total; progress?.Report(new ScanProgress(false, _found, 0)); }

        public void FileRead() { Interlocked.Increment(ref _read); Report(isListing: false); }

        private void Report(bool isListing)
        {
            var last = Interlocked.Read(ref _lastReport);
            if (progress is null || Stopwatch.GetElapsedTime(last) < ReportInterval) return;
            // Of several threads arriving together, one reports.
            if (Interlocked.CompareExchange(ref _lastReport, Stopwatch.GetTimestamp(), last) == last)
                progress.Report(new ScanProgress(isListing, _found, Volatile.Read(ref _read)));
        }
    }

    private void ScanDirectory(DirectoryInfo directory, FileTreeNode parent, ScanOptions options,
        GitIgnore? gitIgnore, Reporter reporter, CancellationToken token)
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
                    reporter.FileFound();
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
                ScanDirectory(subDirectory, node, options, gitIgnore?.Enter(subDirectory.FullName), reporter, token);
                if (node.Children.Count > 0) parent.AddChild(node);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { logger.LogWarning(ex, "Cannot enumerate directory {Path}", directory.FullName); }
    }

    private void InspectFiles(List<FileTreeNode> files, Reporter reporter, CancellationToken token)
    {
        reporter.StartReading(files.Count);
        Parallel.ForEach(files, new ParallelOptions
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
                file.ExtraBytes = facts.ExtraBytes;
                file.BacktickRun = facts.BacktickRun;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { logger.LogWarning(ex, "Cannot read file {Path}", file.FullPath); }
            reporter.FileRead();
        });
    }
}
