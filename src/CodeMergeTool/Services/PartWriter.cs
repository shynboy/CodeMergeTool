using System.IO;
using CodeMergeTool.Models;

namespace CodeMergeTool.Services;

/// <summary>Writes blocks into the parts laid out by a <see cref="PartPlanner"/>.</summary>
public sealed class PartWriter(PartPlanner planner, Func<int, TextWriter> openPart, CancellationToken token) : IAsyncDisposable
{
    private TextWriter? _writer;
    private MergeBlock? _block;
    private long _contentLeft;
    private long _room;
    private bool _partIsFull;

    public long CharactersWritten { get; private set; }

    public async Task BeginAsync(MergeBlock block, long expectedContent)
    {
        if (planner.StartsNewPart(block, expectedContent))
        {
            await ClosePartAsync();
            planner.NextPart();
        }
        _block = block;
        _contentLeft = expectedContent;
        await WriteRawAsync(block.Open.AsMemory());
        _room = planner.Room(block, _contentLeft);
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
                planner.NextPart(_block);
                await WriteRawAsync(_block.ContinuedOpen.AsMemory());
                _room = planner.Room(_block, _contentLeft);
                _partIsFull = false;
            }
            var take = (int)Math.Min(content.Length, _room);
            _partIsFull = take == _room;
            // Keep the two halves of an emoji or similar character together.
            if (take < content.Length && take > 1 && char.IsHighSurrogate(content.Span[take - 1])) take--;
            await WriteRawAsync(content[..take]);
            _room -= take;
            _contentLeft -= take;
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
        _writer ??= openPart(planner.Part);
        await _writer.WriteAsync(text, token);
        planner.Written(text.Length);
        CharactersWritten += text.Length;
    }

    private async Task ClosePartAsync()
    {
        if (_writer is null) return;
        await _writer.DisposeAsync();
        _writer = null;
    }

    public async ValueTask DisposeAsync() => await ClosePartAsync();
}
