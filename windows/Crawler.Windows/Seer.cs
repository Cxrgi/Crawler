using System.Diagnostics;
using Crawler.Core;
using SkiaSharp;
using static Crawler.Windows.Native;

namespace Crawler.Windows;

/// <summary>
/// Die Augen der Spinnen: fotografiert die sichtbaren Monitore ab, sucht darin Halte-Punkte
/// (Bildanalyse) und liest in der Nähe der Spinnen echte Wörter (Windows-Texterkennung).
/// Alles bleibt im Speicher und wird beim nächsten Durchlauf überschrieben.
/// </summary>
internal sealed class Seer : IDisposable
{
    public sealed class Output
    {
        public List<Anchor> Anchors;
        public List<SeenWord> Words;
        public SKRect? Motion;
        public float MotionStrength;
        public float[] Lum;
        public int LumCols, LumRows;
        public float LumCell;
        public int OcrWords;
        public long Millis;
    }

    readonly Func<List<ScreenInfo>> monitors;
    readonly Func<HashSet<int>> hidden;
    readonly Func<bool> wanted;
    readonly Func<List<(float x, float y)>> spiders;
    readonly Func<HashSet<string>> favs;
    readonly Func<(float x, float y, float w, float h)> virtualBounds;
    readonly Action<Output> deliver;
    readonly float density;
    readonly Thread thread;
    readonly AutoResetEvent trigger = new(false);
    volatile bool stop;
    readonly Dictionary<int, (Capture cap, Vision vis)> perMonitor = new();
    readonly Ocr ocr = new();
    long lastOcr;
    List<SeenWord> lastWords = new();
    public string OcrLanguage => ocr.Available ? ocr.Language : "nicht verfügbar";

    public Seer(float density, Func<List<ScreenInfo>> monitors, Func<HashSet<int>> hidden, Func<bool> wanted,
                Func<List<(float, float)>> spiders, Func<HashSet<string>> favs,
                Func<(float, float, float, float)> virtualBounds, Action<Output> deliver)
    {
        this.density = density;
        this.monitors = monitors;
        this.hidden = hidden;
        this.wanted = wanted;
        this.spiders = spiders;
        this.favs = favs;
        this.virtualBounds = virtualBounds;
        this.deliver = deliver;
        thread = new Thread(Loop) { IsBackground = true, Name = "crawler-see", Priority = ThreadPriority.BelowNormal };
        thread.Start();
    }

    /// <summary>Bald neu hinschauen (Fensterwechsel, Scrollen, Klick).</summary>
    public void Trigger() => trigger.Set();

    void Loop()
    {
        int wait = 300;
        while (!stop)
        {
            trigger.WaitOne(wait);
            if (stop) break;
            if (!wanted())
            {
                wait = 1000;
                continue;
            }
            try
            {
                var sw = Stopwatch.StartNew();
                float changed = SeeOnce(out var output);
                output.Millis = sw.ElapsedMilliseconds;
                deliver(output);
                // ruhiger Bildschirm → seltener hinschauen; langsamer PC → auch
                wait = (int)Math.Clamp(changed > 0.002f ? 450 : 1200, sw.ElapsedMilliseconds * 3, 4000);
            }
            catch (Exception e)
            {
                Log.Write("see", e);
                wait = 2000;
            }
        }
    }

    float SeeOnce(out Output output)
    {
        output = new Output { Anchors = new List<Anchor>() };
        var mons = monitors();
        var hide = hidden();
        var vb = virtualBounds();
        var spidersNow = spiders();
        float changedMax = 0;
        SKRect? motion = null;
        float motionStrength = 0;
        // Helligkeitsraster über alle Monitore (Weltkoordinaten = Bildschirm − linke obere Ecke)
        float lumCell = 16;
        int lcols = Math.Max(1, (int)Math.Ceiling(vb.w / lumCell)), lrows = Math.Max(1, (int)Math.Ceiling(vb.h / lumCell));
        var lum = new float[lcols * lrows];
        Array.Fill(lum, -1f);
        bool doOcr = ocr.Available && Environment.TickCount64 - lastOcr > 1500 && spidersNow.Count > 0;
        var words = new List<SeenWord>();
        var fav = favs();

        for (int i = 0; i < mons.Count; i++)
        {
            if (hide.Contains(i)) continue;
            var m = mons[i].Bounds;
            if (!perMonitor.TryGetValue(i, out var pm))
            {
                pm = (new Capture(), new Vision());
                perMonitor[i] = pm;
            }
            if (!pm.cap.Grab(m)) continue;
            var res = pm.vis.Analyze(pm.cap.Buffer, pm.cap.Width, pm.cap.Height, pm.cap.Stride, m.Left, m.Top, density);
            changedMax = Math.Max(changedMax, res.Changed);
            if (res.Motion != null && res.MotionStrength > motionStrength)
            {
                motion = res.Motion;
                motionStrength = res.MotionStrength;
            }
            // Helligkeit einsortieren
            for (int r = 0; r < res.LumRows; r++)
                for (int c = 0; c < res.LumCols; c++)
                {
                    int gc = (int)((m.Left - vb.x + c * res.LumCell) / lumCell), gr = (int)((m.Top - vb.y + r * res.LumCell) / lumCell);
                    if (gc >= 0 && gc < lcols && gr >= 0 && gr < lrows) lum[gr * lcols + gc] = res.Lum[r * res.LumCols + c];
                }
            var anchors = res.Anchors;

            // Texterkennung in der Nähe der Spinnen auf diesem Monitor
            if (doOcr)
            {
                foreach (var (sx, sy) in spidersNow)
                {
                    if (sx < m.Left || sx >= m.Right || sy < m.Top || sy >= m.Bottom) continue;
                    int rw = (int)(1000 * density), rh = (int)(640 * density);
                    int x0 = Math.Clamp((int)sx - m.Left - rw / 2, 0, Math.Max(0, m.Width - rw));
                    int y0 = Math.Clamp((int)sy - m.Top - rh / 2, 0, Math.Max(0, m.Height - rh));
                    rw = Math.Min(rw, m.Width - x0);
                    rh = Math.Min(rh, m.Height - y0);
                    if (words.Any(wd => wd.R.MidX >= m.Left + x0 && wd.R.MidX < m.Left + x0 + rw
                                        && wd.R.MidY >= m.Top + y0 && wd.R.MidY < m.Top + y0 + rh) && words.Count > 0)
                        continue; // Bereich schon gelesen (Spinnen nah beieinander)
                    var read = ocr.Read(pm.cap.Buffer, pm.cap.Stride, x0, y0, rw, rh, m.Left, m.Top);
                    words.AddRange(read);
                    // erkannte Wörter ersetzen die geschätzten Wort-Rechtecke in diesem Bereich
                    var region = new SKRect(m.Left + x0, m.Top + y0, m.Left + x0 + rw, m.Top + y0 + rh);
                    anchors.RemoveAll(a => a.Kind == Anchor.Word && region.Contains(a.R.MidX, a.R.MidY)
                                           && read.Any(wd => wd.R.IntersectsWith(a.R)));
                    foreach (var wd in read)
                    {
                        var a = new Anchor(wd.R, Anchor.Word);
                        Anchor.MarkFav(a, wd.Text, fav);
                        anchors.Add(a);
                    }
                }
            }
            else
            {
                // Lieblingswörter aus der letzten Texterkennung weiter markieren
                foreach (var wd in lastWords)
                {
                    if (!fav.Any()) break;
                    var a = new Anchor(wd.R, Anchor.Word);
                    Anchor.MarkFav(a, wd.Text, fav);
                    if (a.Fav && wd.R.MidX >= m.Left && wd.R.MidX < m.Right && wd.R.MidY >= m.Top && wd.R.MidY < m.Bottom)
                        anchors.Add(a);
                }
            }
            output.Anchors.AddRange(anchors);
        }
        // Monitore, die es nicht mehr gibt, vergessen
        foreach (var k in perMonitor.Keys.Where(k => k >= mons.Count).ToList())
        {
            perMonitor[k].cap.Dispose();
            perMonitor.Remove(k);
        }
        if (doOcr)
        {
            lastOcr = Environment.TickCount64;
            lastWords = words;
        }
        output.Words = doOcr ? words : null;
        output.OcrWords = lastWords.Count;
        output.Motion = motion;
        output.MotionStrength = motionStrength;
        output.Lum = lum;
        output.LumCols = lcols;
        output.LumRows = lrows;
        output.LumCell = lumCell;
        return changedMax;
    }

    public void Dispose()
    {
        stop = true;
        trigger.Set();
    }
}
