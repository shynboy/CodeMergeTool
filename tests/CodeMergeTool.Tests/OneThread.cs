using System.Collections.Concurrent;

namespace CodeMergeTool.Tests;

/// <summary>Runs a test the way the app runs: everything after an await comes back to the same thread.</summary>
internal sealed class OneThread : SynchronizationContext
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _work = [];

    public override void Post(SendOrPostCallback d, object? state)
    {
        // Progress reports may still arrive when the test is over.
        try { _work.Add((d, state)); }
        catch (InvalidOperationException) { }
    }

    public static void Run(Func<Task> test)
    {
        var previous = Current;
        var context = new OneThread();
        SetSynchronizationContext(context);
        try
        {
            var task = test();
            task.ContinueWith(_ => context._work.CompleteAdding(), TaskScheduler.Default);
            foreach (var (callback, state) in context._work.GetConsumingEnumerable()) callback(state);
            task.GetAwaiter().GetResult();
        }
        finally { SetSynchronizationContext(previous); }
    }
}
