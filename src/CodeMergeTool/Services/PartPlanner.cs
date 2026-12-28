using CodeMergeTool.Models;

namespace CodeMergeTool.Services;

/// <summary>
/// Decides where one part ends and the next begins. The estimate and the export both follow it, so they agree.
/// With a size limit, a block that does not fit moves to a new part and is divided only when larger than a part.
/// With a set number of parts, each takes an even share of what is left. A part may run up to a tenth over or under
/// its share to avoid dividing a block, and the last part takes everything that remains.
/// </summary>
public sealed class PartPlanner(ExportSettings settings, long expectedTotal)
{
    private const double Tolerance = 0.1;
    private readonly bool _byCount = settings.Mode == ExportMode.FixedCount;
    private readonly long _limit = settings.Mode == ExportMode.SizeLimit ? settings.MaxCharactersPerFile : long.MaxValue;
    private long _remaining = expectedTotal;
    private double _share = expectedTotal / (double)Math.Max(1, settings.PartCount);
    private long _current;

    public int Part { get; private set; } = 1;

    private bool IsLastPart => Part >= settings.PartCount;

    public bool StartsNewPart(MergeBlock block, long content)
    {
        if (_current == 0) return false;
        var frame = block.Open.Length + block.Close.Length;
        if (!_byCount) return _current > _limit - frame - content;
        return !IsLastPart && _current + frame + content > _share * (1 + Tolerance) && _current + frame > _share * (1 - Tolerance);
    }

    /// <summary>Content of the open block that the current part still takes. Always positive, so that a split cannot stall.</summary>
    public long Room(MergeBlock block, long contentLeft)
    {
        if (!_byCount) return Math.Max(2, _limit - _current - block.Close.Length);
        if (IsLastPart || _current + contentLeft + block.Close.Length <= _share * (1 + Tolerance)) return long.MaxValue;
        return Math.Max(2, (long)_share - _current - block.Close.Length);
    }

    public void Written(long characters)
    {
        _current += characters;
        _remaining -= characters;
    }

    /// <param name="divided">The block carrying on in the new part, which repeats its opening and closing text.</param>
    public void NextPart(MergeBlock? divided = null)
    {
        Part++;
        _current = 0;
        if (divided is not null) _remaining += divided.ContinuedOpen.Length + divided.Close.Length;
        _share = _remaining / (double)Math.Max(1, settings.PartCount - Part + 1);
    }
}
