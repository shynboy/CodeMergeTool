using System.IO;
using System.Text;
using CodeMergeTool.Models;
using Microsoft.Extensions.Logging;

namespace CodeMergeTool.Services;

public sealed class ExportService(ILogger<ExportService> logger) : IExportService
{
    private const int WriteBuffer = 64 * 1024;
    /// <summary>One reader is made for each file. Larger buffers would go to the large object heap, which is cleaned so rarely that thousands of files add up.</summary>
    private const int ReadBuffer = 16 * 1024;
    private static readonly Encoding Utf8 = new UTF8Encoding(false);

    public async Task<ExportResult> ExportAsync(IReadOnlyList<FileTreeNode> files, ExportSettings settings, IReadOnlySet<int> leftOut,
        IProgress<ExportProgress> progress, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(settings.OutputFolder);
        var output = new List<string>();
        var (complete, characters, marks, warnings) = await MergeAsync(files, settings, part =>
        {
            if (leftOut.Contains(part)) return TextWriter.Null;
            var path = Path.Combine(settings.OutputFolder, OutputNaming.FileName(settings.OutputBaseName, settings.Mode, settings.Format, part));
            var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None,
                WriteBuffer, FileOptions.Asynchronous | FileOptions.SequentialScan);
            output.Add(path);
            return new StreamWriter(stream, Utf8);
        }, progress, cancellationToken);
        progress.Report(new ExportProgress("Export completed.", 100));
        var exported = marks.Where(x => x.IsContent && !leftOut.Contains(x.Part) && complete.Contains(x.Path!)).Select(x => x.Path).Distinct().Count();
        return new ExportResult(output, exported, warnings.Count, characters, warnings);
    }

    public async Task<MergedText> BuildAsync(IReadOnlyList<FileTreeNode> files, ExportSettings settings,
        IProgress<ExportProgress> progress, CancellationToken cancellationToken)
    {
        var parts = new List<StringWriter>();
        var (_, _, marks, warnings) = await MergeAsync(files, settings, _ =>
        {
            var writer = new StringWriter();
            parts.Add(writer);
            return writer;
        }, progress, cancellationToken);
        return new MergedText(parts.Select(x => x.ToString()).ToList(),
            Enumerable.Range(1, parts.Count).Select(part => (IReadOnlyList<PartMark>)marks.Where(x => x.Part == part).ToList()).ToList(), warnings);
    }

    private async Task<(HashSet<string> Complete, long Characters, IReadOnlyList<PartMark> Marks, List<string> Warnings)> MergeAsync(IReadOnlyList<FileTreeNode> files,
        ExportSettings settings, Func<int, TextWriter> openPart, IProgress<ExportProgress> progress, CancellationToken token)
    {
        var warnings = new List<string>();
        var complete = new HashSet<string>();
        var tree = settings.IncludeStructure ? MergeFormat.DrawTree(files, settings.Sources) : [];
        var planner = new PartPlanner(settings, MergeFormat.UndividedLength(files, settings, MergeFormat.TreeLength(tree)));
        await using var writer = new PartWriter(planner, openPart, token);

        if (settings.IncludeStructure)
        {
            await writer.BeginAsync(MergeFormat.Structure(settings), MergeFormat.TreeLength(tree));
            for (var i = 0; i < tree.Count; i++)
            {
                writer.Mark(tree[i].Path);
                await writer.WriteAsync((i == tree.Count - 1 ? tree[i].Text : tree[i].Text + "\n").AsMemory());
            }
            await writer.EndAsync();
        }

        var buffer = new char[ReadBuffer];
        for (var index = 0; index < files.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var file = files[index];
            progress.Report(new ExportProgress($"Reading {file.Name}...", index * 100d / files.Count));

            // Only reading may fail for one file; a failed write ends the whole merge.
            StreamReader reader;
            int read;
            try
            {
                reader = new StreamReader(new FileStream(file.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                    bufferSize: 0, FileOptions.Asynchronous | FileOptions.SequentialScan), Encoding.UTF8, true, (int)Math.Clamp(file.Length, 1024, ReadBuffer));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Skip(file, ex); continue; }

            using (reader)
            {
                try { read = await reader.ReadAsync(buffer.AsMemory(), token); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Skip(file, ex); continue; }

                await writer.BeginAsync(MergeFormat.File(file, settings), file.CharacterCount, file.FullPath);
                var whole = true;
                while (read > 0)
                {
                    await writer.WriteAsync(buffer.AsMemory(0, read));
                    try { read = await reader.ReadAsync(buffer.AsMemory(), token); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Skip(file, ex); whole = false; break; }
                }
                await writer.EndAsync();
                if (whole) complete.Add(file.FullPath);
            }
        }
        return (complete, writer.CharactersWritten, writer.Marks, warnings);

        void Skip(FileTreeNode file, Exception ex)
        {
            warnings.Add($"{file.FullPath}: {ex.Message}");
            logger.LogWarning(ex, "Skipped file {Path}", file.FullPath);
        }
    }
}
