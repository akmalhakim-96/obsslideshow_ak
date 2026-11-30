using System.Collections.Concurrent;

namespace SlideBridge;

/// <summary>One dedicated STA thread; every PowerPoint COM call runs on it.</summary>
public sealed class StaDispatcher : IDisposable
{
    readonly BlockingCollection<Action> _queue = new();
    readonly Thread _thread;

    public StaDispatcher()
    {
        _thread = new Thread(() =>
        {
            foreach (var work in _queue.GetConsumingEnumerable()) work();
        }) { IsBackground = true, Name = "PowerPoint COM" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    public T Invoke<T>(Func<T> fn, int timeoutMs = 15000)
    {
        if (Thread.CurrentThread == _thread) return fn();
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Add(() =>
        {
            try { tcs.SetResult(fn()); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        if (!tcs.Task.Wait(timeoutMs)) throw new TimeoutException("PowerPoint tidak menjawab (sibuk?)");
        return tcs.Task.GetAwaiter().GetResult();
    }

    public void Invoke(Action fn, int timeoutMs = 15000) => Invoke(() => { fn(); return 0; }, timeoutMs);

    public void Dispose() => _queue.CompleteAdding();
}
