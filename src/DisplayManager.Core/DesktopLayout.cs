using static DisplayManager.Core.WindowsDisplayApi;

namespace DisplayManager.Core;

internal static class DesktopLayout
{
    public static void Check(SourceMode[] sources)
    {
        int primary = Array.FindIndex(sources, mode => mode.X == 0 && mode.Y == 0);
        if (primary < 0)
            throw new InvalidOperationException("The primary display must stay on. Choose a different primary display in Windows Settings first.");

        var bounds = sources.Select(mode =>
            new Bounds(mode.X, mode.Y, (long)mode.X + mode.Width, (long)mode.Y + mode.Height)).ToArray();
        var neighbors = bounds.Select(_ => new List<int>()).ToArray();

        for (int i = 0; i < bounds.Length; i++)
        {
            for (int j = i + 1; j < bounds.Length; j++)
            {
                var a = bounds[i];
                var b = bounds[j];
                long x = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left);
                long y = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
                if (x > 0 && y > 0)
                    throw new InvalidOperationException("The change would overlap desktop sources.");
                if ((x == 0 && y > 0) || (y == 0 && x > 0))
                {
                    neighbors[i].Add(j);
                    neighbors[j].Add(i);
                }
            }
        }

        var reachable = new HashSet<int> { primary };
        var pending = new Queue<int>();
        pending.Enqueue(primary);
        while (pending.TryDequeue(out int index))
        {
            foreach (int neighbor in neighbors[index])
            {
                if (reachable.Add(neighbor))
                    pending.Enqueue(neighbor);
            }
        }

        if (reachable.Count != bounds.Length)
            throw new InvalidOperationException("The change would leave a gap between desktop sources and require moving a remaining display.");
    }

    private readonly record struct Bounds(long Left, long Top, long Right, long Bottom);
}
