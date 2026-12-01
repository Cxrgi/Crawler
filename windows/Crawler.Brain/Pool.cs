namespace Crawler.Brain;

/// <summary>
/// Eigene Arbeits-Threads mit niedriger Priorität: Die KI nutzt freie Rechenzeit, macht aber
/// sofort Platz, wenn du etwas tust.
/// </summary>
public sealed class Pool : IDisposable
{
    readonly Thread[] workers;
    readonly AutoResetEvent[] go;
    readonly CountdownEvent done;
    Action<int, int> body;
    int n, chunks, next;
    volatile bool stop;

    public int Size => workers.Length + 1;

    public Pool(int threads)
    {
        int extra = Math.Max(0, threads - 1);
        workers = new Thread[extra];
        go = new AutoResetEvent[extra];
        done = new CountdownEvent(1);
        for (int i = 0; i < extra; i++)
        {
            int id = i;
            go[i] = new AutoResetEvent(false);
            workers[i] = new Thread(() => Work(id)) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "crawler-brain-" + i };
            workers[i].Start();
        }
    }

    void Work(int id)
    {
        while (true)
        {
            go[id].WaitOne();
            if (stop) return;
            Chunks();
            done.Signal();
        }
    }

    void Chunks()
    {
        while (true)
        {
            int c = Interlocked.Increment(ref next) - 1;
            if (c >= chunks) return;
            int a = (int)((long)n * c / chunks), b = (int)((long)n * (c + 1) / chunks);
            body(a, b);
        }
    }

    /// <summary>Teilt 0..n in Stücke auf und rechnet sie auf allen Threads.</summary>
    public void Run(int count, Action<int, int> work)
    {
        if (workers.Length == 0 || count < 2)
        {
            work(0, count);
            return;
        }
        body = work;
        n = count;
        chunks = Math.Min(count, Size * 4);
        next = 0;
        done.Reset(workers.Length);
        foreach (var g in go) g.Set();
        Chunks();
        done.Wait();
        body = null;
    }

    public void Dispose()
    {
        stop = true;
        foreach (var g in go) g.Set();
    }
}
