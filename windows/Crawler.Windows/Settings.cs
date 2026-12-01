using System.Text.Json;

namespace Crawler.Windows;

/// <summary>Einstellungen, gespeichert unter %APPDATA%\Crawler\settings.json.</summary>
public sealed class Settings
{
    public const string DefaultFavs = "Spinne, Crawler, Netz, Fliege, Bug, Web, Käfer, Kaffee";

    public bool Enabled { get; set; } = true;
    public int Scale { get; set; } = 100;
    public int Speed { get; set; } = 100;
    public bool Label { get; set; } = true;
    public bool Hud { get; set; } = true;
    public List<int> Active { get; set; } = new() { 1 };
    public bool Tap { get; set; } = true;
    public bool FsHide { get; set; } = true;
    public List<string> Blocked { get; set; } = new();
    public string Favs { get; set; } = DefaultFavs;
    public bool Autostart { get; set; }
    public bool GlitchSkin { get; set; }
    public bool Thoughts { get; set; }
    public int V3Count { get; set; } = 1;
    public bool AiThoughts { get; set; } = true;
    /// <summary>V3 darf ab und zu auf den Bildschirm schauen (wenn die Augen-Datei da ist).</summary>
    public bool Eyes { get; set; } = true;

    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Crawler");
    static string FilePath => Path.Combine(Dir, "settings.json");

    public event Action Changed;

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
                // früher gab es "V2 Glitch" als eigenes Modell (Nummer 4) – jetzt ist Glitch ein Skin
                if (s.Active.Remove(4))
                {
                    if (!s.Active.Contains(2)) s.Active.Add(2);
                    s.GlitchSkin = true;
                    s.Active.Sort();
                }
                s.Active.RemoveAll(id => Crawler.Core.SpiderKind.ById(id) == null);
                return s;
            }
        }
        catch { }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
        Changed?.Invoke();
    }

    public HashSet<string> FavSet()
    {
        var set = new HashSet<string>();
        foreach (var s in (Favs ?? "").Split(',', ';', '\n'))
        {
            var t = s.Trim().ToLowerInvariant();
            if (t.Length >= 2) set.Add(t);
        }
        return set;
    }

    public void SetActive(int id, bool on)
    {
        Active.Remove(id);
        if (on) Active.Add(id);
        Active.Sort();
    }
}
