using CodeMergeTool.Models;

namespace CodeMergeTool.Services;

public interface IExportService
{
    /// <summary>Writes the merged output to files in the output folder.</summary>
    Task<ExportResult> ExportAsync(IReadOnlyList<FileTreeNode> files, ExportSettings settings,
        IProgress<ExportProgress> progress, CancellationToken cancellationToken);

    /// <summary>Builds the same output in memory, one text per part.</summary>
    Task<MergedText> BuildAsync(IReadOnlyList<FileTreeNode> files, ExportSettings settings,
        IProgress<ExportProgress> progress, CancellationToken cancellationToken);
}

public sealed record ExportProgress(string Message, double Percent);

public sealed record MergedText(IReadOnlyList<string> Parts, IReadOnlyList<string> Warnings);
