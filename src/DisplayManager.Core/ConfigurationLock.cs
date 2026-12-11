namespace DisplayManager.Core;

internal static class ConfigurationLock
{
    public static T Run<T>(Func<T> operation)
    {
        using var mutex = new Mutex(false, @"Local\DisplayManager.Configuration");
        try
        {
            if (!mutex.WaitOne(0))
                throw new InvalidOperationException("Another DisplayManager configuration command is in progress.");
        }
        catch (AbandonedMutexException)
        {
            // Windows granted the mutex after its previous owner exited.
        }

        try
        {
            return operation();
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }
}
