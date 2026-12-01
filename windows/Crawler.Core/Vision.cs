using SkiaSharp;

namespace Crawler.Core;

/// <summary>
/// "Sehen" ohne Bedienungshilfe: findet in einem (verkleinerten) Bildschirmfoto Bereiche mit
/// Kontrast – Wörter, Icons, Buttons – und liefert sie als Halte-Punkte. Außerdem erkennt es
/// Bewegung (z.B. ein laufendes Video) und misst die Helligkeit. Läuft komplett lokal.
/// </summary>
public sealed class Vision
{
    public sealed class Result
    {
        public List<Anchor> Anchors = new();
        public SKRect? Motion;      // Bildschirmkoordinaten
        public float MotionStrength;
        public float Changed;        // Anteil des Bildes, der sich seit dem letzten Mal geändert hat
        public float[] Lum;          // Helligkeit pro Zelle
        public int LumCols, LumRows;
        public float LumCell;        // Zellgröße in Bildschirmpixeln
    }

    // pro Monitor: Vorschaubild vom letzten Mal + "Wärme" der Bewegung
    byte[] prevThumb;
    float[] heat;
    int tw, th;

    /// <summary>
    /// Analysiert ein BGRA-Bildschirmfoto in voller Auflösung. (originX, originY) = Lage des
    /// Monitors auf dem Bildschirm. Formen werden auf halber Auflösung gesucht (schnell), Wörter
    /// mit der vollen Auflösung getrennt (genau).
    /// </summary>
    public Result Analyze(byte[] bgra, int fw, int fh, int stride, float originX, float originY, float density)
    {
        var res = new Result();
        var full = new byte[fw * fh];
        for (int y = 0; y < fh; y++)
        {
            int row = y * stride, o = y * fw;
            for (int x = 0; x < fw; x++)
            {
                int i = row + x * 4;
                full[o + x] = (byte)((bgra[i + 2] * 77 + bgra[i + 1] * 150 + bgra[i] * 29) >> 8);
            }
        }
        int w = fw / 2, h = fh / 2;
        var gray = new byte[w * h];
        for (int y = 0; y < h; y++)
        {
            int a = 2 * y * fw, b = a + fw, o = y * w;
            for (int x = 0; x < w; x++)
                gray[o + x] = (byte)((full[a + 2 * x] + full[a + 2 * x + 1] + full[b + 2 * x] + full[b + 2 * x + 1]) >> 2);
        }
        const float scale = 2f;
        Luminance(gray, w, h, scale, res);
        MotionCheck(gray, w, h, scale, originX, originY, res);
        fullGray = full;
        fullW = fw;
        Components(gray, w, h, scale, originX, originY, density, res);
        fullGray = null;
        return res;
    }

    [ThreadStatic] static byte[] fullGray;
    [ThreadStatic] static int fullW;

    // ------------------------------------------------------------ Helligkeit
    static void Luminance(byte[] g, int w, int h, float scale, Result res)
    {
        int cell = Math.Max(4, (int)MathF.Round(16 / scale));
        int cols = Math.Max(1, w / cell), rows = Math.Max(1, h / cell);
        var lum = new float[cols * rows];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                int sum = 0, n = 0;
                for (int y = r * cell; y < (r + 1) * cell; y += 2)
                    for (int x = c * cell; x < (c + 1) * cell; x += 2)
                    {
                        sum += g[y * w + x];
                        n++;
                    }
                lum[r * cols + c] = sum / (255f * Math.Max(1, n));
            }
        res.Lum = lum;
        res.LumCols = cols;
        res.LumRows = rows;
        res.LumCell = cell * scale;
    }

    // ------------------------------------------------------------ Bewegung
    void MotionCheck(byte[] g, int w, int h, float scale, float ox, float oy, Result res)
    {
        const int cell = 8;
        int cw = w / cell, ch = h / cell;
        var thumb = new byte[cw * ch];
        for (int r = 0; r < ch; r++)
            for (int c = 0; c < cw; c++)
            {
                int sum = 0;
                for (int y = 0; y < cell; y += 2)
                    for (int x = 0; x < cell; x += 2)
                        sum += g[(r * cell + y) * w + c * cell + x];
                thumb[r * cw + c] = (byte)(sum / 16);
            }
        if (prevThumb == null || tw != cw || th != ch)
        {
            prevThumb = thumb;
            heat = new float[cw * ch];
            tw = cw;
            th = ch;
            res.Changed = 1;
            return;
        }
        int changed = 0;
        var changedCell = new bool[cw * ch];
        for (int i = 0; i < thumb.Length; i++)
            if (Math.Abs(thumb[i] - prevThumb[i]) > 14)
            {
                changed++;
                changedCell[i] = true;
            }
        prevThumb = thumb;
        float frac = changed / (float)thumb.Length;
        res.Changed = frac;
        // Ganzer Bildschirm anders = Fensterwechsel/Scrollen, keine "Bewegung"
        bool usable = frac < 0.45f;
        int minC = int.MaxValue, minR = int.MaxValue, maxC = -1, maxR = -1, hot = 0;
        for (int i = 0; i < heat.Length; i++)
        {
            heat[i] = heat[i] * 0.7f + (usable && changedCell[i] ? 1 : 0);
            if (heat[i] < 1.6f) continue; // in mehreren Bildern nacheinander geändert
            hot++;
            int c = i % cw, r = i / cw;
            minC = Math.Min(minC, c);
            maxC = Math.Max(maxC, c);
            minR = Math.Min(minR, r);
            maxR = Math.Max(maxR, r);
        }
        if (hot >= 12)
        {
            float area = (maxC - minC + 1) * (maxR - minR + 1);
            if (area < cw * ch * 0.8f && hot / area > 0.25f)
            {
                res.Motion = new SKRect(ox + minC * cell * scale, oy + minR * cell * scale,
                    ox + (maxC + 1) * cell * scale, oy + (maxR + 1) * cell * scale);
                res.MotionStrength = Math.Min(1, hot / area);
            }
        }
    }

    // ------------------------------------------------------------ Formen
    void Components(byte[] g, int w, int h, float scale, float ox, float oy, float density, Result res)
    {
        // 1) Kantenbild
        var edge = new bool[w * h];
        const int T = 30;
        for (int y = 1; y < h - 1; y++)
        {
            int o = y * w;
            for (int x = 1; x < w - 1; x++)
            {
                int gx = Math.Abs(g[o + x + 1] - g[o + x - 1]);
                int gy = Math.Abs(g[o + x + w] - g[o + x - w]);
                if (gx > T || gy > T) edge[o + x] = true;
            }
        }
        float d = density / scale; // Bildpixel pro dp
        // 2) Lange gerade Kanten (Fensterränder, Trennlinien, Taskleistenkante) entfernen –
        //    sonst hängt alles zu einer riesigen Fläche zusammen
        int longRun = (int)(70 * d);
        for (int y = 0; y < h; y++)
        {
            int o = y * w, run = 0;
            for (int x = 0; x <= w; x++)
            {
                if (x < w && edge[o + x]) { run++; continue; }
                if (run > longRun) for (int k = x - run; k < x; k++) edge[o + k] = false;
                run = 0;
            }
        }
        for (int x = 0; x < w; x++)
        {
            int run = 0;
            for (int y = 0; y <= h; y++)
            {
                if (y < h && edge[y * w + x]) { run++; continue; }
                if (run > longRun) for (int k = y - run; k < y; k++) edge[k * w + x] = false;
                run = 0;
            }
        }
        // 3) Zusammenhängende Bereiche (Union-Find)
        var label = new int[w * h];
        var parent = new List<int> { 0 };
        int Find(int a)
        {
            while (parent[a] != a)
            {
                parent[a] = parent[parent[a]];
                a = parent[a];
            }
            return a;
        }
        void Unite(int a, int b)
        {
            a = Find(a);
            b = Find(b);
            if (a != b) parent[Math.Max(a, b)] = Math.Min(a, b);
        }
        for (int y = 0; y < h; y++)
        {
            int o = y * w;
            for (int x = 0; x < w; x++)
            {
                if (!edge[o + x]) continue;
                int l = 0;
                if (x > 0 && edge[o + x - 1]) l = label[o + x - 1];
                if (y > 0)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int xx = x + dx;
                        if (xx < 0 || xx >= w || !edge[o - w + xx]) continue;
                        int u = label[o - w + xx];
                        if (l == 0) l = u; else if (u != l) Unite(l, u);
                    }
                }
                if (l == 0)
                {
                    l = parent.Count;
                    parent.Add(l);
                }
                label[o + x] = l;
            }
        }
        var boxes = new Dictionary<int, (int x0, int y0, int x1, int y1, int n)>();
        for (int y = 0; y < h; y++)
        {
            int o = y * w;
            for (int x = 0; x < w; x++)
            {
                int l = label[o + x];
                if (l == 0) continue;
                l = Find(l);
                if (boxes.TryGetValue(l, out var b))
                    boxes[l] = (Math.Min(b.x0, x), Math.Min(b.y0, y), Math.Max(b.x1, x), Math.Max(b.y1, y), b.n + 1);
                else boxes[l] = (x, y, x, y, 1);
            }
        }

        // 4) Einordnen: kleine Teile zu Wörtern verbinden, große Textblöcke zerschneiden
        float minText = 4 * d, maxText = 30 * d;
        var small = new List<Box>();
        var outBoxes = new List<(Box b, int kind)>();
        foreach (var b in boxes.Values)
        {
            if (b.n < 3) continue;
            var box = new Box(b.x0, b.y0, b.x1 + 1, b.y1 + 1, b.n);
            float bw = box.X1 - box.X0, bh = box.H;
            if (bh <= maxText && bw <= 420 * d) small.Add(box);
            else if (IsIcon(box, d)) outBoxes.Add((box, Anchor.Item));
            else if (bw * bh < w * h * 0.5f) Cut(edge, g, w, box, d, outBoxes, 0);
        }
        foreach (var b in MergeIntoWords(small, d))
        {
            float bw = b.X1 - b.X0, bh = b.H;
            if (bw < 3 * d || bh < 3 * d) continue;
            if (bh >= minText && bw > bh * 2.5f) SplitWords(edge, w, (int)b.X0, (int)b.X1, (int)b.Y0, (int)b.Y1, d, outBoxes);
            else if (bh >= minText && bw >= bh * 0.5f) outBoxes.Add((b, Anchor.Word));
            else if (IsIcon(b, d)) outBoxes.Add((b, Anchor.Item));
        }
        foreach (var (b, kind) in outBoxes)
        {
            res.Anchors.Add(new Anchor(new SKRect(ox + b.X0 * scale, oy + b.Y0 * scale, ox + b.X1 * scale, oy + b.Y1 * scale), kind));
            if (res.Anchors.Count >= 1500) break;
        }
    }

    static bool IsIcon(Box b, float d)
    {
        float bw = b.X1 - b.X0, bh = b.H;
        float fill = b.N / Math.Max(1, bw * bh);
        return bw >= 12 * d && bh >= 12 * d && bw <= 130 * d && bh <= 130 * d && bw / bh < 3 && bh / bw < 3 && fill > 0.08f;
    }

    /// <summary>Großen Block per Zeilen-/Spalten-Lücken in Zeilen und Wörter zerschneiden.</summary>
    static void Cut(bool[] edge, byte[] g, int w, Box b, float d, List<(Box, int)> outp, int depth)
    {
        int x0 = (int)b.X0, x1 = (int)b.X1, y0 = (int)b.Y0, y1 = (int)b.Y1;
        float maxText = 30 * d;
        // Zeilen: Reihen mit (fast) keinen Kanten trennen
        var rows = new int[y1 - y0];
        for (int y = y0; y < y1; y++)
        {
            int n = 0, o = y * w;
            for (int x = x0; x < x1; x++) if (edge[o + x]) n++;
            rows[y - y0] = n;
        }
        int rowThr = Math.Max(0, (int)((x1 - x0) * 0.004f));
        var bands = Runs(rows, rowThr, 1);
        if (bands.Count == 1 && depth > 0 && (bands[0].b - bands[0].a) > maxText) bands = new List<(int a, int b)>();
        foreach (var (a, bb) in bands)
        {
            int by0 = y0 + a, by1 = y0 + bb;
            int bh = by1 - by0;
            if (bh < 3 * d) continue;
            if (bh > maxText)
            {
                // Zeilen, die sich berühren (Unterlängen/Oberlängen): an den "Tälern" im Zeilenprofil teilen
                var valleys = Valleys(rows, a, bb, (int)(4 * d));
                if (valleys.Count > 0)
                {
                    int prev = by0;
                    foreach (int v in valleys.Append(by1 - y0).Select(v => y0 + v))
                    {
                        if (v - prev >= 3 * d && v - prev <= maxText) SplitWords(edge, w, x0, x1, prev, v, d, outp);
                        else if (v - prev > maxText && depth < 3)
                        {
                            var sub = Tight(edge, w, x0, prev, x1, v);
                            if (sub != null) Cut(edge, g, w, sub, d, outp, depth + 1);
                        }
                        prev = v;
                    }
                    continue;
                }
                // zu hoch für eine Zeile: senkrecht in Spalten teilen und weiter schneiden
                if (depth >= 3) continue;
                var cols = new int[x1 - x0];
                for (int x = x0; x < x1; x++)
                {
                    int n = 0;
                    for (int y = by0; y < by1; y++) if (edge[y * w + x]) n++;
                    cols[x - x0] = n;
                }
                foreach (var (ca, cb) in Runs(cols, 0, (int)(6 * d)))
                {
                    var sub = Tight(edge, w, x0 + ca, by0, x0 + cb, by1);
                    if (sub == null) continue;
                    if (IsIcon(sub, d)) outp.Add((sub, Anchor.Item));
                    else Cut(edge, g, w, sub, d, outp, depth + 1);
                }
                continue;
            }
            SplitWords(edge, w, x0, x1, by0, by1, d, outp);
        }
    }

    /// <summary>
    /// Eine Textzeile an Wortlücken teilen – in voller Auflösung und nach "Tinte" (Abstand zur
    /// Hintergrundfarbe), weil die schmalen Wortlücken in Kanten und halber Auflösung verschwimmen.
    /// </summary>
    static void SplitWords(bool[] edge, int w, int x0, int x1, int by0, int by1, float d, List<(Box, int)> outp)
    {
        var fg = fullGray;
        int fw = fullW;
        int fx0 = x0 * 2, fx1 = x1 * 2, fy0 = by0 * 2, fy1 = by1 * 2;
        var hist = new int[256];
        for (int y = fy0; y < fy1; y++)
            for (int x = fx0; x < fx1; x++) hist[fg[y * fw + x]]++;
        int bg = Array.IndexOf(hist, hist.Max());
        var cols = new int[fx1 - fx0];
        for (int x = fx0; x < fx1; x++)
        {
            int n = 0;
            for (int y = fy0; y < fy1; y++) if (Math.Abs(fg[y * fw + x] - bg) > 60) n++;
            cols[x - fx0] = n;
        }
        int gap = Math.Max(4, (int)(0.2f * (fy1 - fy0)));
        foreach (var (fa, fb) in Runs(cols, 0, gap))
        {
            int ca = fa / 2, cb = (fb + 1) / 2;
            var word = Tight(edge, w, x0 + ca, by0, x0 + cb, by1);
            if (word == null) continue;
            float ww = word.X1 - word.X0;
            if (ww >= word.H * 0.5f && word.H >= 3 * d) outp.Add((word, Anchor.Word));
        }
    }

    /// <summary>Täler im Zeilenprofil zwischen a und b (relativ), mindestens minDist auseinander.</summary>
    static List<int> Valleys(int[] rows, int a, int b, int minDist)
    {
        var res = new List<int>();
        int max = 0;
        for (int i = a; i < b; i++) max = Math.Max(max, rows[i]);
        int thr = Math.Max(1, max / 4);
        int last = a;
        int i0 = a + minDist;
        while (i0 < b - minDist)
        {
            // tiefsten Punkt im nächsten Fenster suchen
            int best = -1, bestV = int.MaxValue;
            for (int i = i0; i < Math.Min(b - minDist, i0 + minDist * 3); i++)
                if (rows[i] < bestV) { bestV = rows[i]; best = i; }
            if (best < 0) break;
            if (bestV <= thr && best - last >= minDist)
            {
                res.Add(best);
                last = best;
                i0 = best + minDist;
            }
            else i0 += minDist;
        }
        return res;
    }

    /// <summary>Bereiche mit Werten über thr; Lücken kleiner als minGap werden überbrückt.</summary>
    static List<(int a, int b)> Runs(int[] v, int thr, int minGap)
    {
        var res = new List<(int, int)>();
        int start = -1, lastOn = -1;
        for (int i = 0; i < v.Length; i++)
        {
            if (v[i] > thr)
            {
                if (start < 0) start = i;
                else if (i - lastOn - 1 >= minGap)
                {
                    res.Add((start, lastOn + 1));
                    start = i;
                }
                lastOn = i;
            }
        }
        if (start >= 0) res.Add((start, lastOn + 1));
        return res;
    }

    static Box Tight(bool[] edge, int w, int x0, int y0, int x1, int y1)
    {
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1, n = 0;
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
                if (edge[y * w + x])
                {
                    n++;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
        return n < 3 ? null : new Box(minX, minY, maxX + 1, maxY + 1, n);
    }

    sealed class Box
    {
        public float X0, Y0, X1, Y1;
        public int N;
        public bool Dead;
        public Box(float x0, float y0, float x1, float y1, int n) { X0 = x0; Y0 = y0; X1 = x1; Y1 = y1; N = n; }
        public float H => Y1 - Y0;
    }

    /// <summary>Nebeneinanderliegende Buchstaben (kleiner Abstand, gleiche Zeile) zu Wörtern verbinden.</summary>
    static List<Box> MergeIntoWords(List<Box> items, float d)
    {
        items.Sort((a, b) => a.X0.CompareTo(b.X0));
        // Punkte (i, ä) an den Buchstaben darunter hängen und echte Zeilennachbarn verbinden
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < items.Count; i++)
            {
                var a = items[i];
                if (a.Dead) continue;
                for (int j = i + 1; j < items.Count; j++)
                {
                    var b = items[j];
                    if (b.Dead) continue;
                    if (b.X0 > a.X1 + Math.Max(a.H, 6)) break;
                    float h = Math.Max(a.H, b.H);
                    if (h > 60) continue;
                    float overlapY = Math.Min(a.Y1, b.Y1) - Math.Max(a.Y0, b.Y0);
                    float gap = b.X0 - a.X1;
                    bool sameLine = overlapY > 0.5f * Math.Min(a.H, b.H) && Math.Abs(a.H - b.H) < 0.8f * h;
                    bool letterGap = gap <= Math.Max(1f, 0.2f * h);
                    bool dot = (b.H < 0.45f * a.H || a.H < 0.45f * b.H) && gap <= 1 && Math.Abs((a.Y0 + a.Y1) / 2 - (b.Y0 + b.Y1) / 2) < h;
                    if ((sameLine && letterGap) || dot)
                    {
                        a.X0 = Math.Min(a.X0, b.X0);
                        a.Y0 = Math.Min(a.Y0, b.Y0);
                        a.X1 = Math.Max(a.X1, b.X1);
                        a.Y1 = Math.Max(a.Y1, b.Y1);
                        a.N += b.N;
                        b.Dead = true;
                    }
                }
            }
            items = items.Where(x => !x.Dead).OrderBy(x => x.X0).ToList();
        }
        return items;
    }
}
