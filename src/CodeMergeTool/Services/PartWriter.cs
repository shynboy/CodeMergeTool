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
    private string? _path;
    private long _position;
    private readonly List<PartMark> _marks = [];

    /// <summary>Characters in all parts, except those opened as <see cref="TextWriter.Null"/>.</summary>
    public long CharactersWritten { get; private set; }

    /// <summary>Where the text about each file or folder starts.</summary>
    public IReadOnlyList<PartMark> Marks => _marks;

    /// <param name="path">File that the whole block is about, if any.</param>
    public async Task BeginAsync(MergeBlock block, long expectedContent, string? path = null)
    {
        if (planner.StartsNewPart(block, expectedContent))
        {
            await ClosePartAsync();
            planner.NextPart();
        }
        _block = block;
        _contentLeft = expectedContent;
        _path = path;
        Mark(path);
        await WriteRawAsync(block.Open.AsMemory());
        MarkFile(isCode: true);
        _room = planner.Room(block, _contentLeft);
        _partIsFull = false;
    }

    /// <summary>Notes that the text written next is about this file or folder.</summary>
    public void Mark(string? path) => _marks.Add(new PartMark(planner.Part, _position, path, IsContent: _path is not null));

    private void MarkFile(bool isCode)
    {
        if (_path is not null) _marks.Add(new PartMark(planner.Part, _position, _path, IsContent: true, isCode));
    }

    public async Task WriteAsync(ReadOnlyMemory<char> content)
    {
        while (!content.IsEmpty)
        {
            if (_partIsFull)
            {
                MarkFile(isCode: false);
                await WriteRawAsync(_block!.Close.AsMemory());
                await ClosePartAsync();
                planner.NextPart(_block);
                Mark(_path);
                await WriteRawAsync(_block.ContinuedOpen.AsMemory());
                MarkFile(isCode: true);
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
        if (_path is null) Mark(null); else MarkFile(isCode: false);
        await WriteRawAsync(_block!.Close.AsMemory());
        _block = null;
    }

    private async Task WriteRawAsync(ReadOnlyMemory<char> text)
    {
        _writer ??= openPart(planner.Part);
        await _writer.WriteAsync(text, token);
        planner.Written(text.Length);
        _position += text.Length;
        if (_writer != TextWriter.Null) CharactersWritten += text.Length;
    }

    private async Task ClosePartAsync()
    {
        if (_writer is null) return;
        await _writer.DisposeAsync();
        _writer = null;
        _position = 0;
    }

    public async ValueTask DisposeAsync() => await ClosePartAsync();
}
