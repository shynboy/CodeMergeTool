namespace CodeMergeTool.Services;

/// <summary>
/// Hands memory back to Windows after heavy work. .NET would keep it for later, which makes sense for a server
/// but not for a window that mostly waits beside a browser.
/// </summary>
public static class MemoryTrimmer
{
    private const long WorthTrimming = 32 * 1024 * 1024;
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(2);
    private static long _allocatedAtLastTrim;
    private static int _turn;

    /// <summary>Trims once no other call has come for a moment, and only if there was enough work since the last time.</summary>
    public static async void TrimSoon()
    {
        var turn = Interlocked.Increment(ref _turn);
        await Task.Delay(Quiet).ConfigureAwait(false);
        if (turn != Volatile.Read(ref _turn) || GC.GetTotalAllocatedBytes() - Interlocked.Read(ref _allocatedAtLastTrim) < WorthTrimming) return;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        Interlocked.Exchange(ref _allocatedAtLastTrim, GC.GetTotalAllocatedBytes());
    }
}
