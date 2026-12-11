namespace DisplayManager.Core;

internal sealed class ConfirmationDeadline
{
    public static readonly TimeSpan Duration = TimeSpan.FromSeconds(20);
    private readonly TimeProvider clock;
    private readonly long started;

    public ConfirmationDeadline(TimeProvider? clock = null)
    {
        this.clock = clock ?? TimeProvider.System;
        started = this.clock.GetTimestamp();
    }

    public TimeSpan Remaining
    {
        get
        {
            var remaining = Duration - clock.GetElapsedTime(started);
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }
    }

    public bool CanKeep(CancellationToken cancellation = default) =>
        !cancellation.IsCancellationRequested && Remaining > TimeSpan.Zero;
}
