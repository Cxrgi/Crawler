namespace Crawler.Core;

/// <summary>
/// Gedächtnis von V3. Bleibt nur auf diesem PC (der Host speichert es als JSON).
/// Positionen sind Bildschirmkoordinaten, damit sie auch nach Monitorwechseln stimmen.
/// </summary>
public sealed class Memory
{
    public const int Cell = 96;

    /// <summary>Lieblingsplätze: Rasterzelle "x,y" → wie oft sie dort geruht hat.</summary>
    public Dictionary<string, int> Spots { get; set; } = new();
    public float? HomeX { get; set; }
    public float? HomeY { get; set; }
    /// <summary>Programmname → Minuten insgesamt / heute.</summary>
    public Dictionary<string, double> AppMinutes { get; set; } = new();
    public Dictionary<string, double> TodayMinutes { get; set; } = new();
    public string Today { get; set; } = "";
    public float Trust { get; set; } = 50;
    public int TimesCaught { get; set; }
    public int TimesPetted { get; set; }
    public int TimesScared { get; set; }
    public DateTime FirstMet { get; set; } = DateTime.Now;
    public DateTime LastSeen { get; set; } = DateTime.Now;

    static string Key(float sx, float sy) => $"{(int)Math.Floor(sx / Cell)},{(int)Math.Floor(sy / Cell)}";

    public void AddSpot(float sx, float sy)
    {
        var k = Key(sx, sy);
        Spots[k] = Math.Min(60, Spots.GetValueOrDefault(k) + 1);
        if (Spots.Count > 400)
        {
            // die unwichtigsten vergessen
            foreach (var old in Spots.OrderBy(p => p.Value).Take(100).Select(p => p.Key).ToList()) Spots.Remove(old);
        }
    }

    public int SpotScore(float sx, float sy) => Spots.GetValueOrDefault(Key(sx, sy));

    public (float x, float y)? BestSpot()
    {
        if (Spots.Count == 0) return null;
        var best = Spots.MaxBy(p => p.Value);
        if (best.Value < 4) return null;
        var parts = best.Key.Split(',');
        return ((int.Parse(parts[0]) + 0.5f) * Cell, (int.Parse(parts[1]) + 0.5f) * Cell);
    }

    public void AddAppTime(string app, double minutes)
    {
        if (string.IsNullOrEmpty(app)) return;
        var day = DateTime.Now.ToString("yyyy-MM-dd");
        if (Today != day)
        {
            Today = day;
            TodayMinutes.Clear();
        }
        AppMinutes[app] = AppMinutes.GetValueOrDefault(app) + minutes;
        TodayMinutes[app] = TodayMinutes.GetValueOrDefault(app) + minutes;
    }

    public string TopApp() => AppMinutes.Count == 0 ? null : AppMinutes.MaxBy(p => p.Value).Key;
}
