using CodeMergeTool.Models;

namespace CodeMergeTool.Services;

public interface IExportService
{
    /// <summary>Writes the merged output to files in the output folder.</summary>
    /// <param name="leftOut">Parts that are not written. The other parts stay the same.</param>
    Task<ExportResult> ExportAsync(IReadOnlyList<FileTreeNode> files, ExportSettings settings, IReadOnlySet<int> leftOut,
        IProgress<ExportProgress> progress, CancellationToken cancellationToken);

    /// <summary>Builds the same output in memory, one text per part.</summary>
    Task<MergedText> BuildAsync(IReadOnlyList<FileTreeNode> files, ExportSettings settings,
        IProgress<ExportProgress> progress, CancellationToken cancellationToken);
}

public sealed record ExportProgress(string Message, double Percent);

/// <param name="Marks">For each part, where the text about each file or folder starts, in order.</param>
public sealed record MergedText(IReadOnlyList<string> Parts, IReadOnlyList<IReadOnlyList<PartMark>> Marks, IReadOnlyList<string> Warnings);

/// <param name="Path">Full path, or null where the text belongs to no file or folder.</param>
/// <param name="IsContent">True for the block of a file, false for a line of the folder structure.</param>
/// <param name="IsCode">True for the text of the file itself, without the lines that the block puts around it.</param>
public readonly record struct PartMark(int Part, long Start, string? Path, bool IsContent, bool IsCode = false);
