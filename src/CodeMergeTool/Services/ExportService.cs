using System.IO;
using System.Text;
using CodeMergeTool.Models;
using Microsoft.Extensions.Logging;

namespace CodeMergeTool.Services;

public sealed class ExportService(ILogger<ExportService> logger) : IExportService
{
    private const int BufferSize = 64 * 1024;
    private const string Rule = "==================================================";
    private const string Footer = $"\n{Rule}\nEND FILE\n{Rule}\n";
    private static readonly Encoding Utf8 = new UTF8Encoding(false);

    /// <summary>Characters a file adds to the output, including the lines around its content.</summary>
    public static long OutputLength(FileTreeNode file) => Header(file).Length + file.CharacterCount + Footer.Length;

    private static string Header(FileTreeNode file) => $"\n{Rule}\nFILE: {file.FullPath}\n{Rule}\n";

    public async Task<ExportResult> ExportAsync(IReadOnlyList<FileTreeNode> files, ExportSettings settings,
        IProgress<ExportProgress> progress, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(settings.OutputFolder);
        var output = new List<string>();
        var warnings = new List<string>();
        var skipped = 0;
        long written = 0;
        int exported = 0;
        var total = Math.Max(1, files.Count);
        var writer = new ChunkWriter(settings, output, cancellationToken);

        try
        {
            for (var index = 0; index < files.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var file = files[index];
                try
                {
                    progress.Report(new ExportProgress($"Reading {file.Name}...", index * 100d / total));
                    await writer.WriteAsync(Header(file));
                    await using var stream = new FileStream(file.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                        BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    using var reader = new StreamReader(stream, Encoding.UTF8, true, BufferSize, leaveOpen: false);
                    var buffer = new char[BufferSize];
                    int read;
                    while ((read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
                        await writer.WriteAsync(buffer.AsMemory(0, read));
                    await writer.WriteAsync(Footer);
                    exported++;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
                {
                    skipped++;
                    var warning = $"{file.FullPath}: {ex.Message}";
                    warnings.Add(warning);
                    logger.LogWarning(ex, "Skipped file {Path}", file.FullPath);
                }
                progress.Report(new ExportProgress($"Processed {index + 1} of {total} files...", (index + 1) * 100d / total));
            }
            await writer.CompleteAsync();
            written = writer.CharactersWritten;
            progress.Report(new ExportProgress("Export completed.", 100));
            return new ExportResult(output, exported, skipped, written, warnings);
        }
        catch
        {
            writer.Dispose();
            throw;
        }
    }

    private sealed class ChunkWriter : IDisposable
    {
        private readonly ExportSettings _settings;
        private readonly List<string> _paths;
        private readonly CancellationToken _token;
        private StreamWriter? _writer;
        private int _part = 1;
        private int _currentChars;
        private bool _completed;
        public List<string> OutputFiles { get; } = [];
        public long CharactersWritten { get; private set; }

        public ChunkWriter(ExportSettings settings, List<string> paths, CancellationToken token)
        { _settings = settings; _paths = paths; _token = token; }

        public async Task WriteAsync(string value) => await WriteAsync(value.AsMemory());

        public async Task WriteAsync(ReadOnlyMemory<char> value)
        {
            var offset = 0;
            while (offset < value.Length)
            {
                _token.ThrowIfCancellationRequested();
                EnsureWriter();
                var remaining = _settings.Mode == ExportMode.SingleFile
                    ? value.Length - offset
                    : Math.Min(value.Length - offset, _settings.MaxCharactersPerFile - _currentChars);
                if (remaining <= 0) { await ClosePartAsync(); continue; }
                await _writer!.WriteAsync(value.Slice(offset, remaining), _token);
                offset += remaining;
                _currentChars += remaining;
                CharactersWritten += remaining;
                if (_settings.Mode == ExportMode.MultipleFiles && _currentChars >= _settings.MaxCharactersPerFile)
                    await ClosePartAsync();
            }
        }

        private void EnsureWriter()
        {
            if (_writer is not null) return;
            var name = OutputNaming.FileName(_settings.OutputBaseName, _settings.Mode, _part);
            var path = Path.Combine(_settings.OutputFolder, name);
            _writer = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None,
                64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan), Utf8);
            OutputFiles.Add(path);
            _paths.Add(path);
            _currentChars = 0;
        }

        private async Task ClosePartAsync()
        {
            if (_writer is null) return;
            await _writer.FlushAsync(_token);
            await _writer.DisposeAsync();
            _writer = null;
            _part++;
        }

        public async Task CompleteAsync()
        {
            if (_completed) return;
            await ClosePartAsync();
            _completed = true;
        }

        public void Dispose()
        {
            _writer?.Dispose();
            _writer = null;
        }
    }
}