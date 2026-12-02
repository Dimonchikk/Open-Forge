// Open Forge — одна копія програми: друга лише показує першу й закривається.
using System.Threading;

namespace OpenForge.App;

public sealed class SingleInstance : IDisposable
{
    const string MutexName = "OpenForge3_SingleInstance";
    const string EventName = "OpenForge3_Show";

    readonly Mutex? mutex;
    readonly EventWaitHandle? show;
    readonly RegisteredWaitHandle? wait;

    /// <summary>Чи ця копія — перша (головна).</summary>
    public bool IsFirst { get; }

    public SingleInstance(Action onShowRequested)
    {
        try
        {
            mutex = new Mutex(false, MutexName);
            try { IsFirst = mutex.WaitOne(0); }
            catch (AbandonedMutexException) { IsFirst = true; }   // попередня копія впала — тепер головні ми
            show = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
        }
        catch (UnauthorizedAccessException)
        {
            IsFirst = false;
            return;
        }

        if (!IsFirst)
        {
            show.Set();   // попросити першу копію показатися
            return;
        }
        wait = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => onShowRequested(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public void Dispose()
    {
        wait?.Unregister(null);
        show?.Dispose();
        if (IsFirst)
        {
            try { mutex?.ReleaseMutex(); }
            catch (ApplicationException) { }   // м'ютекс уже звільнено
        }
        mutex?.Dispose();
    }
}
