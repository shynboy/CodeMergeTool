using CodeMergeTool.Models;

namespace CodeMergeTool.Services;

public interface IExportService
{
    Task<ExportResult> ExportAsync(IReadOnlyList<FileTreeNode> files, ExportSettings settings,
        IProgress<ExportProgress> progress, CancellationToken cancellationToken);
}

public sealed record ExportProgress(string Message, double Percent);
