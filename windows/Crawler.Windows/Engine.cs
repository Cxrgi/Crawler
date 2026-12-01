using System.Collections.Concurrent;
using System.Diagnostics;
using Crawler.Core;
using SkiaSharp;

namespace Crawler.Windows;

/// <summary>
/// Eigener Thread für Simulation und Zeichnen – über alle Monitore. Jeder Monitor hat sein
/// eigenes durchsichtiges Fenster; die Spinnen leben in einer gemeinsamen Welt und können von
/// einem Monitor zum anderen laufen. Änderungen an der Szene kommen als Aufträge über Post().
///
/// Akku: Bewegung im Takt des Bildschirms, höchstens ~60 Bilder/s. Ruhen alle Spinnen, nur
/// alle 100 ms nachsehen und nur neu zeichnen, wenn sich etwas ändert. Pro Monitor wird nur das
/// Rechteck neu gezeichnet und übertragen, in dem sich etwas bewegt.
/// </summary>
internal sealed class Engine : IDisposable
{
    public sealed class Screen
    {
        public OverlayWindow Window;
        public SKRect Viewport;   // Weltkoordinaten
        public bool Hidden;
        public int Key;
    }

    readonly Scene scene;
    readonly ConcurrentQueue<(Action<Scene> a, bool dirty)> queue = new();
    readonly AutoResetEvent wake = new(false);
    readonly Thread thread;
    volatile bool stop;
    volatile bool visible;
    volatile List<Screen> screens = new();
    bool needFull = true;

    public volatile bool AllAsleep;
    public volatile bool NeedsLuminance;
    public volatile bool HasSpiders;
    public volatile List<(float x, float y)> SpiderPositions = new();
    public volatile object MoodBox; // (float,float,float,float)?

    public Engine(float density)
    {
        scene = new Scene(density);
        thread = new Thread(Loop) { IsBackground = true, Name = "crawler-render", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }

    /// <summary>Auftrag an die Szene. Leise Aufträge (Mauszeiger, Statistik) wecken die Schleife
    /// nicht und lösen kein Neuzeichnen aus – das spart Akku.</summary>
    public void Post(Action<Scene> a, bool quiet = false)
    {
        queue.Enqueue((a, !quiet));
        if (!quiet) wake.Set();
    }

    public void SetScreens(List<Screen> list)
    {
        screens = list;
        Post(_ => needFull = true);
    }

    public bool Visible
    {
        get => visible;
        set
        {
            if (visible == value) return;
            visible = value;
            Post(_ => needFull = true);
        }
    }

    public void RequestFull() => Post(_ => needFull = true);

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
            else if (!changed && !needFull) wake.WaitOne(100);
            changed |= Drain();
            double now = sw.Elapsed.TotalSeconds;
            double dt = now - last;
            if (busy && dt < minFrame && !changed) continue;
            last = now;
            scene.Step((float)Math.Min(dt, busy ? 0.05 : 0.25));

            bool redraw = needFull || changed || busy || scene.Busy || scene.WantsIdleRedraw;
            if (redraw)
            {
                bool full = needFull;
                needFull = false;
                foreach (var s in screens)
                {
                    if (s.Hidden) continue;
                    try
                    {
                        lock (s.Window.Gate)
                        {
                            var surface = s.Window.Surface;
                            if (surface == null) continue;
                            var dirty = scene.Render(surface.Canvas, s.Viewport, s.Key, !full);
                            if (!dirty.IsEmpty) s.Window.Present(dirty);
                        }
                    }
                    catch (Exception e)
                    {
                        Log.Write("render", e);
                        Thread.Sleep(200);
                    }
                }
            }
            Publish();
        }
    }

    bool Drain()
    {
        bool any = false;
        while (queue.TryDequeue(out var item))
        {
            any |= item.dirty;
            try { item.a(scene); }
            catch (Exception e) { Log.Write("engine", e); }
        }
        return any;
    }

    int publishTick;

    void Publish()
    {
        AllAsleep = scene.AllAsleep;
        NeedsLuminance = scene.NeedsLuminance;
        HasSpiders = scene.HasSpiders;
        if (++publishTick % 10 == 0)
        {
            SpiderPositions = scene.SpiderScreenPositions();
            MoodBox = scene.Mood();
        }
    }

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
            var path = Path.Combine(Settings.Dir, "log.txt");
            if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024) File.Delete(path);
            File.AppendAllText(path, $"{DateTime.Now:s} [{where}] {e}\n");
        }
        catch { }
    }
}
