using System.Diagnostics;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using Crawler.Core;
using SkiaSharp;
using static Crawler.Windows.Native;

namespace Crawler.Windows;

/// <summary>
/// Sucht über die Windows-Bedienungshilfe-Schnittstelle (UI Automation) nach Dingen, an denen
/// sich die Spinnen festhalten können: Desktop-Icons, Taskleisten-Buttons, Buttons, Links,
/// Listeneinträge und Texte im aktiven Fenster – in Browsern und Dokumenten einzelne Wörter.
/// Es werden nur Positionen benutzt; Texte werden nur lokal mit den Lieblingswörtern verglichen.
/// </summary>
internal sealed class Scanner : IDisposable
{
    const int MaxAnchors = 900;
    const int MaxWords = 450;

    readonly Func<bool> wantDeep;
    readonly Action<List<Anchor>, SKRect?> deliver;
    readonly Func<HashSet<string>> favs;
    readonly Func<IntPtr> ownOverlay;
    readonly Thread thread;
    readonly AutoResetEvent trigger = new(false);
    volatile bool stop;
    long earliestNext;

    /// <summary>Lage des fokussierten Elements (Ersatz, wenn kein Textcursor gemeldet wird).</summary>
    public volatile object FocusRect;

    static readonly ControlType[] Grippable =
    {
        ControlType.Text, ControlType.Button, ControlType.Hyperlink, ControlType.ListItem, ControlType.MenuItem,
        ControlType.TabItem, ControlType.TreeItem, ControlType.Image, ControlType.CheckBox, ControlType.RadioButton,
        ControlType.SplitButton, ControlType.DataItem, ControlType.HeaderItem, ControlType.Hyperlink,
    };

    readonly Condition grippableCond;
    readonly CacheRequest cache;

    public Scanner(Func<bool> wantDeep, Func<HashSet<string>> favs, Func<IntPtr> ownOverlay,
                   Action<List<Anchor>, SKRect?> deliver)
    {
        this.wantDeep = wantDeep;
        this.favs = favs;
        this.ownOverlay = ownOverlay;
        this.deliver = deliver;
        grippableCond = new AndCondition(
            new OrCondition(Grippable.Distinct().Select(t => (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, t)).ToArray()),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false));
        cache = new CacheRequest { AutomationElementMode = AutomationElementMode.None, TreeScope = TreeScope.Element };
        cache.Add(AutomationElement.BoundingRectangleProperty);
        cache.Add(AutomationElement.ControlTypeProperty);
        cache.Add(AutomationElement.NameProperty);
        thread = new Thread(Loop) { IsBackground = true, Name = "crawler-scan" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    /// <summary>Bald neu scannen (Fensterwechsel, Scrollen, Klick).</summary>
    public void Trigger() => trigger.Set();

    void Loop()
    {
        while (!stop)
        {
            trigger.WaitOne(2000);
            if (stop) break;
            // kurz warten, bis sich der Bildschirm beruhigt hat; nicht öfter als nötig
            Thread.Sleep(150);
            long wait = earliestNext - Environment.TickCount64;
            if (wait > 0) Thread.Sleep((int)Math.Min(wait, 3000));
            if (!wantDeep()) continue;
            var sw = Stopwatch.StartNew();
            try
            {
                var anchors = Scan(out var focus);
                FocusRect = focus;
                deliver(anchors, null);
            }
            catch (Exception e)
            {
                Log.Write("scan", e);
            }
            // langsame Programme nicht dauernd befragen
            earliestNext = Environment.TickCount64 + Math.Max(400, sw.ElapsedMilliseconds * 2);
        }
    }

    List<Anchor> Scan(out SKRect? focus)
    {
        focus = null;
        var mon = PrimaryMonitor().rcMonitor;
        var screen = new SKRect(mon.Left, mon.Top, mon.Right, mon.Bottom);
        var fav = favs();
        var list = new List<Anchor>();
        var overlay = ownOverlay();

        var fg = GetAncestor(GetForegroundWindow(), GA_ROOT);
        string fgClass = fg == IntPtr.Zero ? "" : ClassOf(fg);
        bool desktopFront = fgClass is "Progman" or "WorkerW" or "";

        // 1) aktives Fenster
        if (!desktopFront && fg != IntPtr.Zero && !IsIconic(fg))
        {
            try
            {
                var root = AutomationElement.FromHandle(fg);
                int before = list.Count;
                AddWords(root, list, screen, fav);
                bool haveWords = list.Count > before;
                AddElements(root, list, screen, fav, skipText: haveWords);
            }
            catch (ElementNotAvailableException) { }
            catch (Exception e) { Log.Write("scan-fg", e); }
            try
            {
                var f = AutomationElement.FocusedElement;
                if (f != null)
                {
                    var r = f.Current.BoundingRectangle;
                    if (!r.IsEmpty && r.Width > 0) focus = new SKRect((float)r.Left, (float)r.Top, (float)r.Right, (float)r.Bottom);
                }
            }
            catch { }
        }

        // 2) Desktop-Icons
        var desktopList = FindDesktopListView();
        if (desktopList != IntPtr.Zero)
        {
            try { AddElements(AutomationElement.FromHandle(desktopList), list, screen, fav, false, ControlType.ListItem); }
            catch (Exception e) { Log.Write("scan-desktop", e); }
        }

        // 3) Taskleiste
        var tray = FindWindow("Shell_TrayWnd", null);
        if (tray != IntPtr.Zero)
        {
            try { AddElements(AutomationElement.FromHandle(tray), list, screen, fav, false); }
            catch (Exception e) { Log.Write("scan-taskbar", e); }
        }

        // Verdeckte Dinge aussortieren: nur behalten, was an seiner Mitte auch wirklich zu sehen ist
        var visible = new List<Anchor>(list.Count);
        foreach (var a in list)
        {
            var p = new POINT { X = (int)a.R.MidX, Y = (int)a.R.MidY };
            var top = GetAncestor(WindowFromPoint(p), GA_ROOT);
            if (top == overlay) { visible.Add(a); continue; }
            string cls = ClassOf(top);
            if (top == fg || cls is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW")
                visible.Add(a);
        }
        return visible;
    }

    static IntPtr FindDesktopListView()
    {
        IntPtr Probe(IntPtr parent)
        {
            var def = FindWindowEx(parent, IntPtr.Zero, "SHELLDLL_DefView", null);
            return def == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(def, IntPtr.Zero, "SysListView32", null);
        }
        var lv = Probe(FindWindow("Progman", null));
        if (lv != IntPtr.Zero) return lv;
        IntPtr worker = IntPtr.Zero;
        while ((worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
        {
            lv = Probe(worker);
            if (lv != IntPtr.Zero) return lv;
        }
        return IntPtr.Zero;
    }

    void AddElements(AutomationElement root, List<Anchor> list, SKRect screen, HashSet<string> fav,
                     bool skipText, ControlType only = null)
    {
        if (list.Count >= MaxAnchors) return;
        Condition cond = only == null ? grippableCond
            : new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, only),
                new PropertyCondition(AutomationElement.IsOffscreenProperty, false));
        AutomationElementCollection found;
        using (cache.Activate()) found = root.FindAll(TreeScope.Descendants, cond);
        float area = screen.Width * screen.Height;
        foreach (AutomationElement e in found)
        {
            if (list.Count >= MaxAnchors) break;
            System.Windows.Rect r;
            ControlType type;
            try
            {
                r = (System.Windows.Rect)e.GetCachedPropertyValue(AutomationElement.BoundingRectangleProperty);
                type = (ControlType)e.GetCachedPropertyValue(AutomationElement.ControlTypeProperty);
            }
            catch { continue; }
            if (r.IsEmpty || r.Width < 6 || r.Height < 6) continue;
            var rect = new SKRect((float)r.Left, (float)r.Top, (float)r.Right, (float)r.Bottom);
            if (!rect.IntersectsWith(screen)) continue;
            if (rect.Width * rect.Height > area * 0.3f) continue;
            if (skipText && type == ControlType.Text) continue;
            var a = new Anchor(rect, type == ControlType.Text ? Anchor.Word : Anchor.Item);
            if (type == ControlType.Text || type == ControlType.Hyperlink)
            {
                string name = null;
                try { name = e.GetCachedPropertyValue(AutomationElement.NameProperty) as string; } catch { }
                if (name != null && name.Length < 80) Anchor.MarkFav(a, name, fav);
            }
            list.Add(a);
        }
    }

    /// <summary>Einzelne Wörter in Dokumenten (Browser, Editoren) über das Text-Muster.</summary>
    void AddWords(AutomationElement root, List<Anchor> list, SKRect screen, HashSet<string> fav)
    {
        var docCond = new OrCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
        var docs = root.FindAll(TreeScope.Descendants, new AndCondition(docCond,
            new PropertyCondition(AutomationElement.IsTextPatternAvailableProperty, true)));
        var budget = Stopwatch.StartNew();
        int words = 0;
        foreach (AutomationElement doc in docs)
        {
            if (words >= MaxWords || budget.ElapsedMilliseconds > 900) break;
            if (doc.GetCurrentPattern(TextPattern.Pattern) is not TextPattern tp) continue;
            TextPatternRange[] ranges;
            try { ranges = tp.GetVisibleRanges(); } catch { continue; }
            foreach (var vr in ranges.Take(8))
            {
                var wr = vr.Clone();
                wr.MoveEndpointByRange(TextPatternRangeEndpoint.End, wr, TextPatternRangeEndpoint.Start);
                for (int guard = 0; guard < MaxWords && words < MaxWords; guard++)
                {
                    if (budget.ElapsedMilliseconds > 900) break;
                    wr.ExpandToEnclosingUnit(TextUnit.Word);
                    if (wr.CompareEndpoints(TextPatternRangeEndpoint.Start, vr, TextPatternRangeEndpoint.End) >= 0) break;
                    string text = wr.GetText(40);
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        System.Windows.Rect[] rects;
                        try { rects = wr.GetBoundingRectangles(); } catch { rects = Array.Empty<System.Windows.Rect>(); }
                        foreach (var r in rects)
                        {
                            if (r.IsEmpty || r.Width < 3 || r.Height < 5) continue;
                            var rect = new SKRect((float)r.Left, (float)r.Top, (float)r.Right, (float)r.Bottom);
                            if (!rect.IntersectsWith(screen)) continue;
                            // Leerzeichen am Ende abschneiden (grob)
                            string trimmed = text.TrimEnd();
                            if (trimmed.Length > 0 && trimmed.Length < text.Length)
                                rect.Right = rect.Left + rect.Width * trimmed.Length / text.Length;
                            var a = new Anchor(rect, Anchor.Word);
                            Anchor.MarkFav(a, trimmed, fav);
                            list.Add(a);
                            words++;
                        }
                    }
                    if (wr.Move(TextUnit.Word, 1) == 0) break;
                }
            }
        }
    }

    public void Dispose()
    {
        stop = true;
        trigger.Set();
    }
}
