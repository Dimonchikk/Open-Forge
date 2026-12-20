// Open Forge — одна копія програми: друга лише показує першу й закривається.
// Якщо другу запустили з /uninstall (Windows → «Програми» → «Видалити»), перша відкриває вікно видалення.
using System.Threading;

namespace OpenForge.App;

public sealed class SingleInstance : IDisposable
{
    const string MutexName = "OpenForge3_SingleInstance";
    const string EventName = "OpenForge3_Show";
    const string UninstallEventName = "OpenForge3_Uninstall";

    readonly Mutex? mutex;
    readonly EventWaitHandle? show, uninstall;
    readonly RegisteredWaitHandle? wait, waitUninstall;

    /// <summary>Чи ця копія — перша (головна).</summary>
    public bool IsFirst { get; }

    public SingleInstance(Action onShowRequested, Action? onUninstallRequested = null, bool askUninstall = false)
    {
        try
        {
            mutex = new Mutex(false, MutexName);
            try { IsFirst = mutex.WaitOne(0); }
            catch (AbandonedMutexException) { IsFirst = true; }   // попередня копія впала — тепер головні ми
            show = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
            uninstall = new EventWaitHandle(false, EventResetMode.AutoReset, UninstallEventName);
        }
        catch (UnauthorizedAccessException)
        {
            IsFirst = false;
            return;
        }

        if (!IsFirst)
        {
            if (askUninstall) uninstall.Set();   // попросити першу копію відкрити вікно видалення
            else show.Set();                     // попросити першу копію показатися
            return;
        }
        wait = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => onShowRequested(), null, Timeout.Infinite, executeOnlyOnce: false);
        if (onUninstallRequested != null)
            waitUninstall = ThreadPool.RegisterWaitForSingleObject(uninstall, (_, _) => onUninstallRequested(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public void Dispose()
    {
        wait?.Unregister(null);
        waitUninstall?.Unregister(null);
        show?.Dispose();
        uninstall?.Dispose();
        if (IsFirst)
        {
            try { mutex?.ReleaseMutex(); }
            catch (ApplicationException) { }   // м'ютекс уже звільнено
        }
        mutex?.Dispose();
    }
}
