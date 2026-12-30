using System.Collections.Concurrent;

namespace Waddamburo.Platform.Sdl;

/// <summary>
/// A thread of its own for work the player waits for, or that waits itself. The shared pool starts with a thread per
/// processor (two on an old PC, three on the Switch): a few downloads or folder checks fill it, and what is asked for
/// next starts up to seconds later.
/// </summary>
public sealed class WorkThread : IDisposable
{
    private readonly BlockingCollection<Task> _work = [], _idle = [];

    public WorkThread(string name) => new Thread(run) { Name = name, IsBackground = true }.Start();

    /// <summary>Runs <paramref name="work"/> after what was asked for before it.</summary>
    public Task<T> Run<T>(Func<T> work)
    {
        var task = new Task<T>(work);
        try { _work.Add(task); }
        catch (InvalidOperationException) { return Task.FromException<T>(new ObjectDisposedException(nameof(WorkThread))); }
        return task;
    }

    /// <summary>Runs <paramref name="work"/> when nothing else is waiting. Keep each piece short.</summary>
    public Task WhenIdle(Action work)
    {
        var task = new Task(work);
        _idle.Add(task);
        return task;
    }

    /// <summary>The thread ends after the work it has.</summary>
    public void Dispose()
    {
        _work.CompleteAdding();
        _idle.CompleteAdding();
    }

    private void run()
    {
        // The first collection that has something is taken from, in this order. (Not disposed: Dispose may be called from the thread.)
        BlockingCollection<Task>[] queues = [_work, _idle];
        while (!queues.All(static queue => queue.IsCompleted))
            try
            {
                if (BlockingCollection<Task>.TryTakeFromAny([.. queues.Where(static queue => !queue.IsCompleted)], out var task, Timeout.Infinite) >= 0)
                    task!.RunSynchronously(TaskScheduler.Default);
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
            {
                // completed while waiting
            }
    }
}
