using System.Collections.Concurrent;
using System.Diagnostics;
using Crawler.Core;
using SkiaSharp;

namespace Crawler.Windows;

/// <summary>
/// Eigener Thread für Simulation und Zeichnen. Alle Änderungen an der Szene kommen als Aufträge
/// über <see cref="Post"/> hier an, damit die Szene nur von diesem Thread angefasst wird.
///
/// Akku: Bewegung läuft im Takt des Bildschirms (DwmFlush), höchstens ~60 Bilder/s. Ruhen alle
/// Spinnen, wird nur alle 100 ms nachgesehen und nur neu gezeichnet, wenn sich etwas ändert.
/// Neu gezeichnet und übertragen wird nur das Rechteck, in dem sich etwas bewegt.
/// </summary>
internal sealed class Engine : IDisposable
{
    readonly OverlayWindow overlay;
    readonly Scene scene;
    readonly ConcurrentQueue<Action<Scene>> queue = new();
    readonly AutoResetEvent wake = new(false);
    readonly Thread thread;
    volatile bool stop;
    volatile bool visible;
    bool needFull = true;

    // vom Render-Thread veröffentlicht, von anderen Threads gelesen
    public volatile bool AllAsleep;
    public volatile bool NeedsLuminance;
    public volatile bool HasSpiders;

    public Engine(OverlayWindow overlay, float density)
    {
        this.overlay = overlay;
        scene = new Scene(density);
        scene.SetSize(overlay.Width, overlay.Height);
        thread = new Thread(Loop) { IsBackground = true, Name = "crawler-render", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }

    public void Post(Action<Scene> a)
    {
        queue.Enqueue(a);
        wake.Set();
    }

    public bool Visible
    {
        get => visible;
        set
        {
            visible = value;
            Post(_ => needFull = true);
        }
    }

    void Loop()
    {
        var sw = Stopwatch.StartNew();
        double last = sw.Elapsed.TotalSeconds;
        const double minFrame = 1.0 / 62;
        while (!stop)
        {
            bool changed = Drain();
            if (!visible)
            {
                Publish();
                wake.WaitOne(250);
                last = sw.Elapsed.TotalSeconds;
                continue;
            }
            bool busy = scene.Busy;
            if (busy)
            {
                if (Native.DwmFlush() != 0) Thread.Sleep(8);
            }
            else if (!changed && !needFull)
            {
                wake.WaitOne(100);
            }
            changed |= Drain();
            double now = sw.Elapsed.TotalSeconds;
            double dt = now - last;
            if (busy && dt < minFrame && !changed) continue;
            last = now;
            scene.Step((float)Math.Min(dt, busy ? 0.05 : 0.25));

            bool redraw = needFull || changed || busy || scene.Busy || scene.WantsIdleRedraw;
            if (redraw)
            {
                try
                {
                    lock (overlay.Gate)
                    {
                        var surface = overlay.Surface;
                        if (surface == null) continue;
                        if (scene.World.Width != overlay.Width || scene.World.Height != overlay.Height)
                        {
                            scene.SetSize(overlay.Width, overlay.Height);
                            needFull = true;
                        }
                        var dirty = scene.Render(surface.Canvas, !needFull);
                        needFull = false;
                        if (!dirty.IsEmpty) overlay.Present(dirty);
                    }
                }
                catch (Exception e)
                {
                    Log.Write("render", e);
                    Thread.Sleep(200);
                }
            }
            Publish();
        }
    }

    bool Drain()
    {
        bool any = false;
        while (queue.TryDequeue(out var a))
        {
            any = true;
            try { a(scene); }
            catch (Exception e) { Log.Write("engine", e); }
        }
        return any;
    }

    void Publish()
    {
        AllAsleep = scene.AllAsleep;
        NeedsLuminance = scene.NeedsLuminance;
        HasSpiders = scene.HasSpiders;
    }

    /// <summary>Alles neu zeichnen (z.B. nach Größenänderung).</summary>
    public void RequestFull() => Post(_ => needFull = true);

    public void Dispose()
    {
        stop = true;
        wake.Set();
        thread.Join(1000);
    }
}

internal static class Log
{
    public static void Write(string where, Exception e)
    {
        try
        {
            Directory.CreateDirectory(Settings.Dir);
            File.AppendAllText(Path.Combine(Settings.Dir, "log.txt"), $"{DateTime.Now:s} [{where}] {e}\n");
        }
        catch { }
    }
}
