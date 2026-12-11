namespace DisplayManager.Core;

internal sealed class SingleInstance : IDisposable
{
    private readonly EventWaitHandle activation;
    private readonly Mutex mutex;
    private RegisteredWaitHandle? listener;

    public SingleInstance(string name)
    {
        activation = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Activate");
        try
        {
            mutex = new Mutex(false, name);
        }
        catch
        {
            activation.Dispose();
            throw;
        }
        try
        {
            IsPrimary = mutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            IsPrimary = true;
        }
    }

    public bool IsPrimary { get; }
    public void SignalPrimary() => activation.Set();

    public void Listen(Action activate) =>
        listener = ThreadPool.RegisterWaitForSingleObject(activation, (_, _) => activate(), null, Timeout.Infinite, false);

    public void Dispose()
    {
        listener?.Unregister(null);
        if (IsPrimary)
            mutex.ReleaseMutex();
        mutex.Dispose();
        activation.Dispose();
    }
}
