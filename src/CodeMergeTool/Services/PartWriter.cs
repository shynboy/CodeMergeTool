using System.IO;
using CodeMergeTool.Models;

namespace CodeMergeTool.Services;

/// <summary>
/// Writes blocks into size-limited parts. A block moves to a new part when it does not fit in the current one,
/// and is divided only when it is larger than a whole part.
/// </summary>
public sealed class PartWriter(ExportSettings settings, Func<int, TextWriter> openPart, CancellationToken token) : IAsyncDisposable
{
    private readonly long _limit = MergeFormat.Limit(settings);
    private TextWriter? _writer;
    private MergeBlock? _block;
    private int _part;
    private long _current;
    private long _roomLeft;
    private bool _partIsFull;

    public long CharactersWritten { get; private set; }

    public async Task BeginAsync(MergeBlock block, long expectedContent)
    {
        if (_current > 0 && _current + block.Open.Length + expectedContent + block.Close.Length > _limit) await ClosePartAsync();
        _block = block;
        await WriteRawAsync(block.Open.AsMemory());
        _roomLeft = MergeFormat.Room(_limit, _current, block);
        _partIsFull = false;
    }

    public async Task WriteAsync(ReadOnlyMemory<char> content)
    {
        while (!content.IsEmpty)
        {
            if (_partIsFull)
            {
                await WriteRawAsync(_block!.Close.AsMemory());
                await ClosePartAsync();
                await WriteRawAsync(_block.ContinuedOpen.AsMemory());
                _roomLeft = MergeFormat.Room(_limit, _current, _block);
                _partIsFull = false;
            }
            var take = (int)Math.Min(content.Length, _roomLeft);
            _partIsFull = take == _roomLeft;
            // Keep the two halves of an emoji or similar character together.
            if (take < content.Length && take > 1 && char.IsHighSurrogate(content.Span[take - 1])) take--;
            await WriteRawAsync(content[..take]);
            _roomLeft -= take;
            content = content[take..];
        }
    }

    public async Task EndAsync()
    {
        await WriteRawAsync(_block!.Close.AsMemory());
        _block = null;
    }

    private async Task WriteRawAsync(ReadOnlyMemory<char> text)
    {
        _writer ??= openPart(++_part);
        await _writer.WriteAsync(text, token);
        _current += text.Length;
        CharactersWritten += text.Length;
    }

    private async Task ClosePartAsync()
    {
        if (_writer is null) return;
        await _writer.DisposeAsync();
        _writer = null;
        _current = 0;
    }

    public async ValueTask DisposeAsync() => await ClosePartAsync();
}
