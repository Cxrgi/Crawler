using SkiaSharp;

namespace Crawler.Core;

/// <summary>
/// Crawler V3 "Smart": Laune (Energie, Hunger, Neugier), Gedächtnis (Lieblingsplätze, Schlafplatz,
/// Vertrauen), Wege mit Sprüngen über Lücken, Spiele mit dem Mauszeiger, Fangen mit anderen V3s,
/// Reaktionen auf gelesene Wörter, Videos anschauen, höflich beim Tippen, Gedankenblasen.
/// </summary>
public sealed partial class Spider
{
    enum Act { None, Wander, Home, Hunt, Stalk, Watch, Chase, Evade, Companion, Inspect }

    public float Energy = 85, Hunger = 25, Curiosity = 55;
    Act act;
    float actTimer;
    List<(float x, float y, bool leap)> path;
    int pathIdx;
    float leapT, leapDur, leapSx, leapSy, leapTx, leapTy, leapH;
    float deadTimer;
    float petTime, heartsTimer;
    bool petAnnounced;
    float caughtTimer;
    string bubbleText;
    float bubbleTimer, bubbleTotal, idleThoughtTimer = 20, thoughtCooldown;
    string smartLabel;
    float smartLabelTimer;
    float restAt;
    bool spotSaved;
    float wordTimer;
    long wordsSeen = -1;
    readonly Dictionary<string, long> reacted = new();
    Spider partner;
    int lastArea = -1;
    bool deepSleep;
    long sleptActivity;

    static readonly string[] Scared = { "error", "fehler", "warnung", "warning", "failed", "fehlgeschlagen", "virus",
        "absturz", "crash", "kritisch", "critical", "gelöscht", "löschen", "delete", "gefahr", "danger" };
    static readonly string[] Laugh = { "haha", "lol", "lmao", "xd", "rofl", "witzig", "lustig", "hehe" };
    static readonly string[] SpiderWords = { "spinne", "spider", "crawler", "bug", "käfer", "insekt", "fliege", "tarantel", "tarantula" };
    static readonly string[] Food = { "pizza", "burger", "essen", "food", "hunger", "döner", "pommes", "snack", "kuchen", "nudeln" };
    static readonly string[] SleepWords = { "müde", "tired", "schlafen", "sleep", "gute nacht", "bett" };

    void SmartInit()
    {
        idleThoughtTimer = 6 + Instance * 9;
    }

    float StepRange() => 150 * dp;

    // ------------------------------------------------------------ Takt
    void SmartUpdate(float dt)
    {
        bool active = State is Travel or Leap;
        if (State == Sleep) Energy += dt * 0.25f;
        else Energy -= dt * (active ? 0.06f * Boost() : 0.015f);
        Hunger += dt * 0.03f;
        Curiosity += (40 - Curiosity) * dt * 0.005f;
        Energy = Math.Clamp(Energy, 0, 100);
        Hunger = Math.Clamp(Hunger, 0, 100);
        Curiosity = Math.Clamp(Curiosity, 0, 100);
        var mem = w.Memory;
        mem.Trust = Math.Clamp(mem.Trust, 0, 100);

        if (bubbleTimer > 0) bubbleTimer -= dt;
        thoughtCooldown -= dt;
        if (smartLabelTimer > 0) smartLabelTimer -= dt;
        if (heartsTimer > 0) heartsTimer -= dt;
        if (caughtTimer > 0) caughtTimer -= dt;
        if (actTimer > 0)
        {
            actTimer -= dt;
            if (actTimer <= 0) EndAct(true);
        }

        if (w.Thoughts && State is not (Sleep or Dead))
        {
            idleThoughtTimer -= dt;
            if (idleThoughtTimer <= 0)
            {
                idleThoughtTimer = 45 + rnd.NextSingle() * 75;
                // ab und zu richtig hinschauen (dauert länger, daher selten)
                if (nextLook < 0) nextLook = w.Now + 60_000; // erst nach einer Minute zum ersten Mal
                bool look = w.CanSee?.Invoke() == true && w.Now >= nextLook;
                Think_(look ? "look" : "idle");
            }
        }

        // Gedächtnis: Plätze, an denen sie gern ruht
        if (State == Rest && act is Act.None or Act.Wander)
        {
            restAt += dt;
            if (restAt > 3 && !spotSaved)
            {
                spotSaved = true;
                mem.AddSpot(X + w.OffX, Y + w.OffY);
            }
        }
        else
        {
            restAt = 0;
            spotSaved = false;
        }

        // Monitorwechsel
        int ai = AreaIndex();
        if (lastArea >= 0 && ai != lastArea && State != Leap) Think_("monitor");
        lastArea = ai;

        if (State is Sleep or Dead or Rappel or Leap) return;
        Cursor(dt);
        MovingTargets();
        wordTimer -= dt;
        if (wordTimer <= 0)
        {
            wordTimer = 0.8f;
            ReactToWords();
        }
    }

    int AreaIndex()
    {
        for (int i = 0; i < w.Areas.Count; i++)
            if (w.Areas[i].Contains(X, Y)) return i;
        return -1;
    }

    // ------------------------------------------------------------ Maus
    void Cursor(float dt)
    {
        var mem = w.Memory;
        if (!w.CursorKnown)
        {
            petTime = 0;
            return;
        }
        float dc = Dist(w.CursorX, w.CursorY, X, Y);

        // Streicheln: Zeiger ruht über ihr
        if (dc < 40 * dp && w.CursorSpeed < 60 * w.Density && State == Rest && act != Act.Hunt)
        {
            petTime += dt;
            if (petTime > 1.2f)
            {
                heartsTimer = 1.2f;
                mem.Trust += dt * 0.8f;
                if (!petAnnounced)
                {
                    petAnnounced = true;
                    mem.TimesPetted++;
                    Think_("pet");
                }
                stateTimer = Math.Max(stateTimer, 1f); // bleibt sitzen
            }
        }
        else
        {
            petTime = Math.Max(0, petTime - dt * 2);
            if (petTime == 0) petAnnounced = false;
        }

        // schnell auf sie zu → flüchten (wenn sie dir nicht traut)
        if (dc < 170 * dp && w.CursorSpeed > 1600 * w.Density && act is not (Act.Hunt or Act.Companion) && startle <= 0)
        {
            float toward = (w.CursorVx * (X - w.CursorX) + w.CursorVy * (Y - w.CursorY)) / Math.Max(1, dc * w.CursorSpeed);
            if (toward > 0.6f && mem.Trust < 60)
            {
                mem.Trust -= 0.5f;
                Flee(w.CursorX, w.CursorY);
                Think_("scared");
            }
        }

        // Jagd: Zeiger gefangen?
        if (act == Act.Hunt && dc < 22 * dp && w.CursorSpeed < 400 * w.Density)
        {
            caughtTimer = 2.5f;
            Hunger = Math.Max(0, Hunger - 60);
            mem.TimesCaught++;
            Think_("caught");
            EndAct(false);
            State = Rest;
            stateTimer = 2.5f;
            Vx = Vy = 0;
        }
    }

    /// <summary>Ziele, die sich bewegen (Zeiger, andere Spinne), jedes Bild nachführen.</summary>
    void MovingTargets()
    {
        float cx = w.CursorX, cy = w.CursorY;
        switch (act)
        {
            case Act.Hunt when w.CursorKnown:
                SetTargetPoint(cx, cy);
                break;
            case Act.Stalk when w.CursorKnown:
            {
                float dx = X - cx, dy = Y - cy, d = Math.Max(1, MathF.Sqrt(dx * dx + dy * dy));
                SetTargetPoint(cx + dx / d * 90 * dp, cy + dy / d * 90 * dp);
                // bewegt sich der Zeiger auf sie zu: einfrieren
                float toward = (w.CursorVx * dx + w.CursorVy * dy) / Math.Max(1, d * w.CursorSpeed);
                if (w.CursorSpeed > 200 * w.Density && toward > 0.5f) burstMoving = false;
                break;
            }
            case Act.Companion when w.CursorKnown:
                SetTargetPoint(cx + 70 * dp, cy + 60 * dp);
                break;
            case Act.Chase when partner != null:
                SetTargetPoint(partner.X, partner.Y);
                if (Dist(X, Y, partner.X, partner.Y) < 34 * dp)
                {
                    // abgeschlagen: Rollen tauschen
                    var p = partner;
                    act = Act.Evade;
                    p.act = Act.Chase;
                    p.partner = this;
                    State = Rest;
                    stateTimer = 0.6f;
                    Think_("tag");
                }
                break;
            case Act.Evade when partner != null:
            {
                float dx = X - partner.X, dy = Y - partner.Y, d = Math.Max(1, MathF.Sqrt(dx * dx + dy * dy));
                SetTargetPoint(X + dx / d * 200 * dp, Y + dy / d * 200 * dp);
                break;
            }
        }
        if (act is Act.Hunt or Act.Stalk or Act.Companion or Act.Chase or Act.Evade && State == Rest && stateTimer <= 0.05f)
            State = Travel;
    }

    void EndAct(bool timeout)
    {
        if (act == Act.Hunt && timeout) Think_("missed");
        if (act is Act.Chase or Act.Evade && partner != null && partner.partner == this)
        {
            partner.act = Act.None;
            partner.partner = null;
        }
        act = Act.None;
        actTimer = 0;
        partner = null;
    }

    // ------------------------------------------------------------ Entscheiden
    void SmartChooseNext()
    {
        var mem = w.Memory;
        if (act is Act.Hunt or Act.Stalk or Act.Companion or Act.Chase or Act.Evade && actTimer > 0)
        {
            BeginTravel();
            return;
        }
        act = Act.None;
        bool cursorHere = w.CursorKnown && w.Inside(w.CursorX, w.CursorY, 0);

        if (Energy < 22 || (w.IdleSeconds() > w.SleepThreshold() && !goingToNotify))
        {
            deepSleep = Energy < 22;
            if (Energy < 22) Think_("tired");
            GoHome();
            return;
        }
        if (Hunger > 70 && cursorHere)
        {
            act = Act.Hunt;
            actTimer = 9f;
            Think_("hunt");
            SetTargetPoint(w.CursorX, w.CursorY);
            BeginTravel();
            return;
        }
        if (w.Motion is SKRect m && w.MotionStrength > 0.3f && w.Now - w.MotionSince > 3000 && Curiosity > 35
            && rnd.NextSingle() < 0.6f && WatchSpot(m, out float wx, out float wy))
        {
            act = Act.Watch;
            actTimer = 25f;
            targetAnchor = null;
            SetTargetPoint(wx, wy);
            Think_("watch");
            BeginTravel();
            PlanPath();
            return;
        }
        var buddy = w.Spiders.FirstOrDefault(o => o != this && o.Kind.Smart && o.State == Rest && o.act == Act.None
                                                 && Dist(o.X, o.Y, X, Y) < 700 * dp);
        if (buddy != null && Energy > 45 && buddy.Energy > 45 && rnd.NextSingle() < 0.2f)
        {
            act = Act.Chase;
            actTimer = 15f;
            partner = buddy;
            buddy.act = Act.Evade;
            buddy.actTimer = 15f;
            buddy.partner = this;
            buddy.State = Travel;
            Think_("tag");
            BeginTravel();
            return;
        }
        if (cursorHere && mem.Trust > 65 && rnd.NextSingle() < 0.25f)
        {
            act = Act.Companion;
            actTimer = 15f;
            BeginTravel();
            return;
        }
        if (cursorHere && mem.Trust < 55 && rnd.NextSingle() < 0.12f)
        {
            act = Act.Stalk;
            actTimer = 10f;
            BeginTravel();
            return;
        }
        act = Act.Wander;
        PickTarget();
        BeginTravel();
        PlanPath();
    }

    bool WatchSpot(SKRect m, out float x, out float y)
    {
        // unter oder neben das Video setzen, nicht drauf
        float gap = 40 * dp;
        var cands = new[] { (m.MidX, m.Bottom + gap), (m.Right + gap, m.MidY), (m.Left - gap, m.MidY), (m.MidX, m.Top - gap) };
        foreach (var (cx, cy) in cands)
            if (w.Inside(cx, cy, Margin()))
            {
                x = cx;
                y = cy;
                return true;
            }
        x = y = 0;
        return false;
    }

    void GoHome()
    {
        var mem = w.Memory;
        if (mem.HomeX == null)
        {
            var best = mem.BestSpot();
            if (best is var (bx, by)) (mem.HomeX, mem.HomeY) = (bx, by);
            else if (w.Status is SKRect st)
            {
                var area = w.AreaAt(st.MidX, st.MidY);
                (mem.HomeX, mem.HomeY) = (st.Right - 80 * dp + w.OffX, area.Bottom - 50 * dp + w.OffY);
            }
            else (mem.HomeX, mem.HomeY) = (X + w.OffX, Y + w.OffY);
        }
        act = Act.Home;
        targetAnchor = null;
        SetTargetPoint(mem.HomeX.Value - w.OffX, mem.HomeY.Value - w.OffY);
        BeginTravel();
        PlanPath();
        stateTimer = 20f;
    }

    float SmartArrive(float rest)
    {
        switch (act)
        {
            case Act.Home:
                act = Act.None;
                sleptActivity = w.LastUserActivity;
                EnterSleep();
                return rest;
            case Act.Watch:
                smartLabel = "schaut zu";
                smartLabelTimer = 10f;
                Curiosity -= 25;
                if (w.Motion is SKRect m) Heading = MathF.Atan2(m.MidY - Y, m.MidX - X);
                return 6 + rnd.NextSingle() * 8;
            case Act.Inspect:
                Curiosity -= 15;
                act = Act.None;
                return 2 + rnd.NextSingle() * 2;
            case Act.Hunt or Act.Stalk or Act.Companion or Act.Chase or Act.Evade:
                return act == Act.Companion ? 1.5f : 0.05f;
        }
        act = Act.None;
        if (Energy < 35) rest *= 1.6f;
        return rest;
    }

    bool SmartShouldWake()
    {
        if (deepSleep) return Energy >= 95 || (w.LastUserActivity != sleptActivity && Energy > 45);
        return w.LastUserActivity != sleptActivity;
    }

    bool SmartMayTwitch() => act != Act.Watch && petTime == 0;
    bool SmartNoPause() => act is Act.Hunt or Act.Chase or Act.Evade or Act.Home;

    float SmartBoost()
    {
        float b = act switch
        {
            Act.Hunt => 1.8f,
            Act.Chase => 1.5f,
            Act.Evade => 1.6f,
            Act.Stalk => 0.45f,
            Act.Home => 0.8f,
            Act.Companion => 0.9f,
            _ => 1f,
        };
        return Energy < 30 ? b * 0.75f : b;
    }

    bool SmartIgnoreGap(Spider o) => (act == Act.Chase && o == partner) || (o.act == Act.Chase && o.partner == this);

    float SmartWeight(Anchor a)
    {
        float wgt = 1 + Math.Min(w.Memory.SpotScore(a.R.MidX + w.OffX, a.R.MidY + w.OffY), 20) / 8f;
        // höflich: nicht dorthin, wo getippt wird
        if (w.Ime is SKRect ime && SKRect.Inflate(ime, 60 * dp, 60 * dp).Contains(a.R.MidX, a.R.MidY)) wgt *= 0.05f;
        return wgt;
    }

    void SmartTyping()
    {
        if (State is Sleep or Dead or Leap || w.Ime is not SKRect ime) return;
        var zone = SKRect.Inflate(ime, 80 * dp, 80 * dp);
        if (zone.Contains(X, Y) && act is Act.None or Act.Wander)
        {
            // höflich Platz machen und von der Seite mitlesen
            Anchor best = null;
            float bd = float.MaxValue;
            foreach (var a in w.Anchors)
            {
                if (zone.Contains(a.R.MidX, a.R.MidY)) continue;
                float d = Dist(a.R.MidX, a.R.MidY, X, Y);
                if (d > 120 * dp && d < 360 * dp && d < bd && w.Inside(a.R.MidX, a.R.MidY, Margin()))
                {
                    bd = d;
                    best = a;
                }
            }
            if (best != null) SetTarget(best);
            else SetTargetPoint(X, zone.Bottom + 60 * dp);
            act = Act.Wander;
            BeginTravelTo(5f);
            smartLabel = "liest mit";
            smartLabelTimer = 6f;
            if (rnd.NextSingle() < 0.4f) Think_("typing");
        }
    }

    bool SmartTap(float tx, float ty)
    {
        var mem = w.Memory;
        float d = Dist(tx, ty, X, Y);
        if (d < 30 * dp && State is not (Sleep or Dead))
        {
            // direkt angeklickt: tot stellen
            mem.Trust -= 4;
            mem.TimesScared++;
            EndAct(false);
            State = Dead;
            deadTimer = 2.5f + rnd.NextSingle() * 2;
            curl = 0;
            Vx = Vy = 0;
            BeginCurl();
            Think_("dead");
            return true;
        }
        if (State == Sleep)
        {
            if (d > 220 * dp) return true;
            Wake();
        }
        if (d < 170 * dp)
        {
            if (mem.Trust > 70)
            {
                // vertraut dir: dreht sich nur um
                Heading = MathF.Atan2(ty - Y, tx - X);
                return true;
            }
            mem.Trust -= 2;
            mem.TimesScared++;
            EndAct(false);
            Flee(tx, ty);
            Think_("scared");
            return true;
        }
        if (d < 600 * dp && Curiosity > 50 && rnd.NextSingle() < 0.5f)
        {
            var snap = NearestAnchor(tx, ty, 60 * dp);
            if (snap != null) SetTarget(snap); else SetTargetPoint(tx, ty);
            act = Act.Inspect;
            BeginTravelTo(8f);
            PlanPath();
        }
        return true;
    }

    void DoDead(float dt)
    {
        CurlLegs(dt, 0.3f);
        deadTimer -= dt;
        if (deadTimer <= 0)
        {
            State = Rest;
            stateTimer = 0.6f;
            foreach (var l in Legs) l.Lost = true;
            Think_("undead");
        }
    }

    // ------------------------------------------------------------ Wörter
    void ReactToWords()
    {
        if (w.WordsVersion == wordsSeen || w.Words.Count == 0) return;
        wordsSeen = w.WordsVersion;
        long now = w.Now;
        foreach (var k in reacted.Where(p => now - p.Value > 90000).Select(p => p.Key).ToList()) reacted.Remove(k);
        foreach (var word in w.Words)
        {
            float d = Dist(word.R.MidX, word.R.MidY, X, Y);
            if (d > 320 * dp) continue;
            string t = word.Text.ToLowerInvariant();
            if (t.Length < 2 || reacted.ContainsKey(t)) continue;
            if (Starts(t, Scared))
            {
                reacted[t] = now;
                Curiosity += 10;
                Flee(word.R.MidX, word.R.MidY);
                Think_("word_scared", word.Text);
                return;
            }
            if (Starts(t, Laugh))
            {
                reacted[t] = now;
                danceTimer = 1.2f;
                danceBase = Heading;
                Think_("word_laugh", word.Text);
                return;
            }
            if (Starts(t, SpiderWords) && act is Act.None or Act.Wander)
            {
                reacted[t] = now;
                act = Act.Inspect;
                SetTargetPoint(word.R.MidX, word.R.Bottom + 30 * dp);
                BeginTravelTo(8f);
                Think_("word_spider", word.Text);
                return;
            }
            if (Starts(t, Food))
            {
                reacted[t] = now;
                Hunger += 10;
                Think_("word_food", word.Text);
                return;
            }
            if (Starts(t, SleepWords))
            {
                reacted[t] = now;
                Energy -= 5;
                Think_("word_sleep", word.Text);
                return;
            }
        }
    }

    static bool Starts(string t, string[] list)
    {
        foreach (var k in list) if (t.StartsWith(k, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>Fenster gewechselt: macht neugierig.</summary>
    public void SmartWindowChanged()
    {
        if (!Kind.Smart) return;
        Curiosity = Math.Min(100, Curiosity + 8);
        if (rnd.NextSingle() < 0.25f) Think_("app");
    }

    /// <summary>Wird mitgetragen (Fenster gezogen).</summary>
    public void SmartRide()
    {
        if (rnd.NextSingle() < 0.3f) Think_("ride");
    }

    // ------------------------------------------------------------ Wege und Sprünge
    void ClearPath()
    {
        path = null;
        pathIdx = 0;
    }

    /// <summary>
    /// Plant den Weg zum Ziel: Läuft über Stellen, an denen sie sich festhalten kann. Ist eine Lücke
    /// länger als ein Schritt, springt sie darüber.
    /// </summary>
    void PlanPath()
    {
        ClearPath();
        float tx = TargetX, ty = TargetY;
        float total = Dist(X, Y, tx, ty);
        if (total < StepRange() || w.Anchors.Count == 0) return;
        float step = 24 * dp, near = 70 * dp;
        int n = (int)(total / step);
        var supported = new bool[n + 1];
        for (int i = 0; i <= n; i++)
        {
            float f = i / (float)n;
            supported[i] = HasAnchorNear(X + (tx - X) * f, Y + (ty - Y) * f, near);
        }
        var pts = new List<(float, float, bool)>();
        int iStart = -1;
        for (int i = 0; i <= n; i++)
        {
            if (!supported[i])
            {
                if (iStart < 0) iStart = i;
                continue;
            }
            if (iStart >= 0)
            {
                float gap = (i - iStart) * step;
                if (gap > StepRange() * 0.8f && gap < 700 * dp)
                {
                    int from = Math.Max(0, iStart - 1);
                    float fa = from / (float)n, fb = i / (float)n;
                    pts.Add((X + (tx - X) * fa, Y + (ty - Y) * fa, false));
                    pts.Add((X + (tx - X) * fb, Y + (ty - Y) * fb, true));
                }
                iStart = -1;
            }
        }
        if (pts.Count == 0) return;
        pts.Add((tx, ty, false));
        path = pts;
        pathIdx = 0;
        var first = path[0];
        TargetX = first.Item1;
        TargetY = first.Item2;
        if (Dist(X, Y, TargetX, TargetY) < 12 * dp) SmartNextWaypoint();
    }

    bool HasAnchorNear(float x, float y, float r)
    {
        foreach (var a in w.Anchors)
        {
            float cx = Clamp(x, a.R.Left, a.R.Right), cy = Clamp(y, a.R.Top, a.R.Bottom);
            if ((cx - x) * (cx - x) + (cy - y) * (cy - y) < r * r) return true;
        }
        return false;
    }

    bool SmartNextWaypoint()
    {
        if (path == null || pathIdx >= path.Count - 1) return false;
        pathIdx++;
        var p = path[pathIdx];
        if (p.leap)
        {
            StartLeap(p.x, p.y);
            return true;
        }
        TargetX = p.x;
        TargetY = p.y;
        return true;
    }

    void ShiftPath(float dx, float dy)
    {
        if (path != null)
            for (int i = 0; i < path.Count; i++) path[i] = (path[i].x + dx, path[i].y + dy, path[i].leap);
        if (State == Leap)
        {
            leapSx += dx;
            leapSy += dy;
            leapTx += dx;
            leapTy += dy;
        }
    }

    void StartLeap(float tx, float ty)
    {
        w.ClampInto(ref tx, ref ty, Margin());
        float d = Dist(X, Y, tx, ty);
        State = Leap;
        leapSx = X;
        leapSy = Y;
        leapTx = tx;
        leapTy = ty;
        leapT = 0;
        leapDur = Clamp(d / (650 * dp * w.Speed), 0.3f, 0.85f);
        leapH = Clamp(d * 0.3f, 30 * dp, 110 * dp);
        Heading = MathF.Atan2(ty - Y, tx - X);
        Vx = Vy = 0;
        if (rnd.NextSingle() < 0.25f) Think_("leap");
    }

    void DoLeap(float dt)
    {
        leapT += dt / leapDur;
        float p = Math.Min(1, leapT);
        X = leapSx + (leapTx - leapSx) * p;
        Y = leapSy + (leapTy - leapSy) * p;
        FlailLegs(dt, 0.4f);
        if (leapT >= 1)
        {
            State = Travel;
            foreach (var l in Legs)
            {
                l.Lift = 0;
                l.Lost = true;
            }
            if (!SmartNextWaypoint()) Arrive();
        }
    }

    /// <summary>Höhe im Sprung (0..1).</summary>
    float SmartLift()
    {
        if (State != Leap) return 0;
        float p = Math.Min(1, leapT);
        return 4 * p * (1 - p) * (leapH / (110 * dp));
    }

    bool SmartBusy() => act is Act.Hunt or Act.Stalk or Act.Companion or Act.Chase or Act.Evade || heartsTimer > 0;
    bool SmartIdleRedraw() => bubbleTimer > 0 || State == Dead || caughtTimer > 0;

    string SmartLabel()
    {
        if (State == Dead) return "† tot";
        if (State == Leap) return "hopp!";
        if (caughtTimer > 0) return "GEFANGEN";
        if (petTime > 1.2f) return "♥ purr";
        switch (act)
        {
            case Act.Hunt: return "jagt";
            case Act.Stalk: return "schleicht";
            case Act.Chase: return "fängt!";
            case Act.Evade: return "flieht!";
            case Act.Home: return "geht heim";
            case Act.Watch when State == Rest: return "schaut zu";
        }
        if (smartLabelTimer > 0 && smartLabel != null) return smartLabel;
        if (Energy < 25) return "müde";
        return null;
    }

    // ------------------------------------------------------------ Gedanken
    long aiPendingSince, aiPendingLimit = 15000;
    long nextLook = -1;
    int aiSeq;
    /// <summary>Letzte KI-Gedanken und Themen (gegen Wiederholungen).</summary>
    public readonly List<string> AiRecent = new();
    public readonly List<string> AiTopics = new();

    void Think_(string ev, string arg = null)
    {
        if (!Kind.Smart || !w.Thoughts) return;
        bool look = ev == "look";
        bool idle = ev == "idle" || look;
        if (!idle && thoughtCooldown > 0) return;
        if (idle && bubbleTimer > 0) return;
        // KI vorhanden: Situation beschreiben, das Modell formuliert im Hintergrund
        // neue Ereignisse ersetzen eine noch laufende Anfrage; Nachdenken (idle) wartet
        bool pending = w.Now - aiPendingSince <= aiPendingLimit;
        if (w.AiRequest != null && (!pending || !idle))
        {
            var ticket = new AiTicket(this, ++aiSeq, AiContext.FoodAllowed(this, ev), AiRecent.ToArray(), look);
            if (look) nextLook = w.Now + 150_000 + rnd.Next(150_000); // alle 2,5–5 Minuten
            if (w.AiRequest(ticket, AiContext.Build(this, ev, arg, w)))
            {
                aiPendingSince = w.Now;
                aiPendingLimit = look ? 150_000 : 15000; // Hinschauen braucht deutlich länger
                if (!idle) thoughtCooldown = 6f; // Nachdenken blockiert keine echten Ereignisse
                return;
            }
        }
        if (w.AiRequest != null && pending && idle) return; // gleich kommt was
        if (look) ev = "idle";
        var text = w.ThoughtGen.Make(this, ev, arg);
        if (string.IsNullOrEmpty(text)) return;
        ShowThought(text);
    }

    void ShowThought(string text)
    {
        bubbleText = text;
        bubbleTotal = bubbleTimer = 3.2f + text.Length * 0.05f;
        thoughtCooldown = 6f;
    }

    /// <summary>Antwort der KI ist da (oder null = fehlgeschlagen → fester Spruch).</summary>
    public void AiThought(int seq, string text, string fallbackEvent = "idle")
    {
        if (seq != aiSeq) return; // veraltet, inzwischen ist etwas anderes passiert
        long waited = w.Now - aiPendingSince;
        aiPendingSince = 0;
        if (!w.Thoughts || State == Sleep && fallbackEvent != "sleep") return;
        if (waited > aiPendingLimit) return; // zu spät, passt nicht mehr
        if (text != null)
        {
            ShowThought(text);
            AiRecent.Add(text);
            while (AiRecent.Count > 8) AiRecent.RemoveAt(0);
        }
        else
        {
            var t = w.ThoughtGen.Make(this, fallbackEvent, null);
            if (!string.IsNullOrEmpty(t)) ShowThought(t);
        }
    }

    /// <summary>Begrüßung nach dem Start.</summary>
    public void SayHello() => Think_("hello");

    void SmartBounds(ref SKRect b)
    {
        if (bubbleTimer > 0) b.Union(new SKRect(X - 140 * w.Density, Y - 170 * dp - 90 * w.Density, X + 140 * w.Density, Y));
        if (heartsTimer > 0) b.Union(new SKRect(X - 40 * dp, Y - 90 * dp, X + 40 * dp, Y));
    }

    void SmartDraw(SKCanvas c)
    {
        if (heartsTimer > 0) DrawHearts(c);
        if (bubbleTimer > 0 && bubbleText != null && w.Thoughts) DrawBubble(c);
    }

    void DrawHearts(SKCanvas c)
    {
        using var p = new SKPaint { IsAntialias = true, Color = Pink };
        for (int i = 0; i < 3; i++)
        {
            float ph = (time * 0.8f + i / 3f) % 1f;
            float hx = X + (i - 1) * 14 * dp + MathF.Sin(ph * 7 + i) * 4 * dp, hy = Y - (20 + ph * 50) * dp;
            float s = (4 + ph * 3) * dp;
            p.Color = Pink.WithAlpha((byte)(255 * MathF.Sin(ph * MathF.PI)));
            using var path = new SKPath();
            path.MoveTo(hx, hy + s * 0.9f);
            path.CubicTo(hx - s * 1.6f, hy - s * 0.2f, hx - s * 0.6f, hy - s * 1.3f, hx, hy - s * 0.4f);
            path.CubicTo(hx + s * 0.6f, hy - s * 1.3f, hx + s * 1.6f, hy - s * 0.2f, hx, hy + s * 0.9f);
            c.DrawPath(path, p);
        }
    }

    void DrawBubble(SKCanvas c)
    {
        float a = Math.Min(1, Math.Min(bubbleTimer / 0.3f, (bubbleTotal - bubbleTimer) / 0.2f));
        if (a <= 0) return;
        byte alpha = (byte)(255 * a);
        var font = new SKFont(Fonts.Sans, 12.5f * w.Density);
        float maxW = 220 * w.Density, pad = 8 * w.Density, lh = font.Size * 1.25f;
        var lines = Wrap(bubbleText, font, maxW);
        float tw = lines.Max(l => Fonts.Measure(l, font));
        float bw = tw + pad * 2, bh = lines.Count * lh + pad * 1.6f;
        var area = w.AreaAt(X, Y);
        float bx = X - bw / 2, by = Y - 70 * dp - bh;
        bool below = by < area.Top + 4;
        if (below) by = Y + 70 * dp;
        bx = Clamp(bx, area.Left + 4, area.Right - bw - 4);
        var rect = new SKRect(bx, by, bx + bw, by + bh);
        using var bg = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha(alpha) };
        using var border = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.6f * w.Density, Color = Ink.WithAlpha(alpha) };
        using var shadowP = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, (byte)(40 * a)) };
        float r = 9 * w.Density;
        c.DrawRoundRect(SKRect.Create(rect.Left + 2 * w.Density, rect.Top + 3 * w.Density, rect.Width, rect.Height), r, r, shadowP);
        // Gedanken-Pünktchen zur Spinne
        float tx0 = X, ty0 = below ? Y + 26 * dp : Y - 26 * dp;
        float ex = Clamp(X, rect.Left + r, rect.Right - r), ey = below ? rect.Top : rect.Bottom;
        for (int i = 0; i < 3; i++)
        {
            float f = (i + 1) / 4f;
            float cx = tx0 + (ex - tx0) * f, cy = ty0 + (ey - ty0) * f;
            float cr = (2 + i * 1.3f) * w.Density;
            c.DrawCircle(cx, cy, cr, bg);
            c.DrawCircle(cx, cy, cr, border);
        }
        c.DrawRoundRect(rect, r, r, bg);
        c.DrawRoundRect(rect, r, r, border);
        using var tp = new SKPaint { IsAntialias = true, Color = Ink.WithAlpha(alpha) };
        Random gr = Glitching() ? fx.StepRandom(11) : null;
        for (int i = 0; i < lines.Count; i++)
        {
            string line = gr != null ? Scramble(lines[i], gr) : lines[i];
            Fonts.Draw(c, line, bx + pad, by + pad * 0.8f + lh * (i + 0.8f), font, tp);
        }
        font.Dispose();
    }

    static List<string> Wrap(string text, SKFont font, float maxW)
    {
        var lines = new List<string>();
        var cur = "";
        foreach (var word in text.Split(' '))
        {
            var test = cur.Length == 0 ? word : cur + " " + word;
            if (Fonts.Measure(test, font) > maxW && cur.Length > 0)
            {
                lines.Add(cur);
                cur = word;
            }
            else cur = test;
        }
        if (cur.Length > 0) lines.Add(cur);
        return lines;
    }
}
