using System;
using System.Threading;

// Один екземпляр на сеанс користувача. Повторний запуск просить перший показати вікно через іменовану подію:
// широкомовне повідомлення вікнам не доходить до прихованого вікна, яке має власника (ShowInTaskbar = false).
sealed class SingleInstance : IDisposable
{
    private readonly Mutex mutex;
    private readonly EventWaitHandle showSignal;
    private RegisteredWaitHandle registration;

    public readonly bool IsFirst;

    public SingleInstance(string name)
    {
        mutex = new Mutex(true, "Local\\" + name, out IsFirst);
        showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\" + name + ".Show");
    }

    public void RequestShow()
    {
        showSignal.Set();
    }

    // Обробник викликається з потоку пулу.
    public void OnShowRequested(Action handler)
    {
        registration = ThreadPool.RegisterWaitForSingleObject(showSignal, delegate { handler(); }, null, Timeout.Infinite, false);
    }

    public void Dispose()
    {
        if (registration != null) registration.Unregister(null);
        showSignal.Dispose();
        if (IsFirst) mutex.ReleaseMutex();
        mutex.Dispose();
    }
}
