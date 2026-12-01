using SkiaSharp;

namespace Crawler.Core;

/// <summary>
/// Eine Spinne: Körper + acht Beine mit inverser Kinematik, deren Füße sich an Wörtern,
/// Icons und Buttons festhalten. Was sie zusätzlich kann, hängt von ihrer SpiderKind ab;
/// das Verhalten von V3 steht in Spider.Smart.cs.
/// </summary>
public sealed partial class Spider
{
    public const int Rest = 0, Travel = 1, Rappel = 2, Sleep = 3, Leap = 4, Dead = 5;

    static readonly SKColor Pink = new(0xFFFF4F7B);
    static readonly SKColor Ink = new(0xFF0E0E0E);
    static readonly SKColor Light = new(0xFFF2F2F2);
    static readonly SKColor Blue = new(0xFF1F45FF);
    const float RearDp = 22;

    public sealed class Leg
    {
        public int Side, Index;
        public float HipAlong, HipSide, RestAlong, RestSide, A, B, C;
        public float FootX, FootY, FromX, FromY, ToX, ToY, T, Lift;
        public bool Stepping, Lost;
        public Anchor Grip, PendingGrip;
        public int Bend = 1;
        public float HipX, HipY, CoxX, CoxY, KneeX, KneeY;
    }

    public readonly SpiderKind Kind;
    readonly World w;
    public readonly Leg[] Legs = new Leg[8];
    readonly Random rnd = new();
    float dp;
    bool skin; // Glitch-Skin aktiv

    public float X, Y, Vx, Vy, Heading;
    public int State = Rest;
    float stateTimer = 1f, burstTimer, regripTimer, twitchTimer = 1f;
    bool burstMoving = true;
    public float TargetX, TargetY;
    float lastTrip;
    Anchor targetAnchor;
    float time;
    /// <summary>Nummer, wenn mehrere Spinnen derselben Art laufen (0 = erste).</summary>
    public int Instance;

    // Launen
    float startle, hopCooldown, keyHopTimer, notifyTimer, danceTimer, danceBase, favTimer, rappelCooldown;
    bool goingToNotify, keyHop, hadIme;
    string favWord;
    float lastFavX = -1e9f, lastFavY = -1e9f;
    long lastFavAt = long.MinValue / 2;

    float ropeX, ropeY, ropeLen, ropeMax, ext, extV, rappelT, swingAmp;
    float curl;
    long sleptAt;
    bool dragging;
    float dragX, dragY;
    float lightMix, lumTimer;
    bool wantLight;

    GlitchFx fx;
    float glitchHopTimer = 3f;
    readonly Random grnd = new();
    SKBitmap noise;
    SKShader noiseShader;

    readonly SKPaint femur = Stroke(), tibia = Stroke(), figStroke = Stroke(), shadowStroke = Stroke();
    readonly SKPaint fill = new() { IsAntialias = true, Color = Ink };
    readonly SKPaint joint = new() { IsAntialias = true, Color = Pink };
    readonly SKPaint footFill = new() { IsAntialias = true, Color = SKColors.White };
    readonly SKPaint footStroke = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, Color = Ink };
    readonly SKPaint figFill = new() { IsAntialias = true };
    readonly SKPaint shadow = new() { IsAntialias = true, Color = new SKColor(0x2E000000) };
    readonly SKPaint hud = new() { IsAntialias = true, Style = SKPaintStyle.Stroke };
    readonly SKPaint silk = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, Color = new SKColor(0xFF9C9C9C) };
    readonly SKPaint labelBg = new() { Color = Blue };
    readonly SKPaint labelText = new() { IsAntialias = true, Color = SKColors.White };
    readonly SKFont labelFont;
    readonly float[] p1 = new float[2], p2 = new float[2];

    static SKPaint Stroke() => new() { IsAntialias = true, Style = SKPaintStyle.Stroke };

    public Spider(SpiderKind kind, World world, int instance = 0)
    {
        Kind = kind;
        w = world;
        Instance = instance;
        for (int i = 0; i < 8; i++)
            Legs[i] = new Leg { Side = i < 4 ? -1 : 1, Index = i % 4, Bend = i < 4 ? -1 : 1 };
        femur.Color = Ink;
        tibia.Color = Ink;
        shadowStroke.Color = new SKColor(0x2E000000);
        labelFont = new SKFont(Fonts.MonoBold, 11.5f * w.Density);
        if (kind.Smart) SmartInit();
        Geometry();
    }

    // ------------------------------------------------------------ Aufbau
    public void Geometry()
    {
        dp = w.Density * w.Scale;
        bool newSkin = w.GlitchSkin;
        if (newSkin && fx == null) fx = new GlitchFx(w.Density);
        if (newSkin && noise == null) RebuildNoise();
        if (!newSkin) fx?.Release();
        skin = newSkin;
        var cap = skin ? SKStrokeCap.Square : SKStrokeCap.Round;
        foreach (var p in new[] { femur, tibia, figStroke, shadowStroke }) p.StrokeCap = cap;

        float[] hipAlong = { 10, 4, -2, -8 };
        float[] restAng = { 38, 78, 112, 148 };
        float[] restRad = { 80, 68, 66, 82 };
        float[] segA = { 50, 42, 40, 52 };
        float[] segB = { 54, 46, 46, 56 };
        foreach (var l in Legs)
        {
            int i = l.Index;
            l.HipAlong = hipAlong[i] * dp;
            l.HipSide = l.Side * 12 * dp;
            double ang = restAng[i] * Math.PI / 180;
            l.RestAlong = (float)Math.Cos(ang) * restRad[i] * dp;
            l.RestSide = l.Side * (float)Math.Sin(ang) * restRad[i] * dp;
            if (skin)
            {
                l.C = 12 * dp;
                l.A = (segA[i] - 5) * dp;
                l.B = (segB[i] - 3) * dp;
            }
            else
            {
                l.C = 0;
                l.A = segA[i] * dp;
                l.B = segB[i] * dp;
            }
        }
        femur.StrokeWidth = 4.4f * dp;
        tibia.StrokeWidth = 3.4f * dp;
        figStroke.StrokeWidth = 3.8f * dp;
        shadowStroke.StrokeWidth = 3.8f * dp;
        footStroke.StrokeWidth = Math.Max(1f, 1.7f * dp);
        hud.StrokeWidth = Math.Max(1f, w.Density);
        silk.StrokeWidth = Math.Max(1f, 0.9f * w.Density);
        labelFont.Size = 11.5f * w.Density;
        if (noise != null) ApplyNoiseShader();
    }

    public void Place(float px, float py, float h)
    {
        X = px;
        Y = py;
        Heading = h;
        TargetX = X;
        TargetY = Y;
        foreach (var l in Legs)
        {
            ToWorld(l.RestAlong, l.RestSide, p1);
            l.FootX = p1[0];
            l.FootY = p1[1];
        }
        foreach (var l in Legs) Solve(l);
    }

    float Margin() => 36 * dp;
    float Reach(Leg l) => l.A + l.B + l.C * 0.6f;

    /// <summary>Bereich, den die Spinne beim Zeichnen belegt (für sparsames Neuzeichnen).</summary>
    public SKRect Bounds()
    {
        float r = (Glitching() ? 175 : 140) * dp;
        var b = new SKRect(X - r, Y - r - 40 * dp, X + r + 170 * w.Density, Y + r);
        if (State == Rappel) b.Union(new SKRect(ropeX - 2, ropeY - 2, ropeX + 2, ropeY + 2));
        if (dragging) b.Union(new SKRect(dragX - 2, dragY - 2, dragX + 2, dragY + 2));
        foreach (var l in Legs) b.Union(new SKRect(l.FootX - 12 * dp, l.FootY - 12 * dp, l.FootX + 12 * dp, l.FootY + 12 * dp));
        if (w.Hud)
            foreach (var l in Legs)
            {
                var g = l.Stepping ? l.PendingGrip : l.Grip;
                if (g != null) b.Union(SKRect.Inflate(g.R, 4, 4));
            }
        if (Kind.Smart) SmartBounds(ref b);
        return b;
    }

    // ------------------------------------------------------------ Takt
    public void Update(float dt)
    {
        time += dt;
        startle -= dt;
        hopCooldown -= dt;
        rappelCooldown -= dt;
        notifyTimer -= dt;
        favTimer -= dt;
        if (Kind.Adaptive) UpdateColor(dt);
        if (skin) UpdateGlitch(dt);
        if (Kind.KeyHop)
        {
            bool ime = w.Ime != null;
            if (ime && !hadIme && State == Rest && rnd.NextSingle() < 0.6f) stateTimer = Math.Min(stateTimer, 0.2f);
            hadIme = ime;
            if (keyHop)
            {
                keyHopTimer -= dt;
                if (keyHopTimer <= 0 || !ime) keyHop = false;
            }
        }
        if (Kind.Smart) SmartUpdate(dt);
        if (State == Sleep) DoSleep(dt);
        else if (State == Rappel) DoRappel(dt);
        else if (State == Leap) DoLeap(dt);
        else if (State == Dead) DoDead(dt);
        else
        {
            Think(dt);
            if (State == Rest || State == Travel)
            {
                Move(dt);
                StepLegs(dt);
            }
        }
        foreach (var l in Legs) Solve(l);
    }

    public bool IsBusy()
    {
        if (State is Travel or Rappel or Leap) return true;
        if (Math.Abs(Vx) + Math.Abs(Vy) > 3 * dp) return true;
        foreach (var l in Legs) if (l.Stepping) return true;
        if (danceTimer > 0 || Glitching()) return true;
        if ((State == Sleep || State == Dead) && curl < 1) return true;
        if (Kind.Smart && SmartBusy()) return true;
        return Kind.Adaptive && Math.Abs(lightMix - (wantLight ? 1 : 0)) > 0.01f;
    }

    public bool WantsIdleRedraw() => State == Sleep || notifyTimer > 0 || (Kind.Smart && SmartIdleRedraw());

    // ------------------------------------------------------------ Gehirn
    void Think(float dt)
    {
        stateTimer -= dt;
        if (State == Rest)
        {
            if (Kind.V2 && !Kind.Smart && !goingToNotify && notifyTimer <= 0 && danceTimer <= 0 && !keyHop
                && w.IdleSeconds() > w.SleepThreshold())
            {
                EnterSleep();
                return;
            }
            if (danceTimer > 0)
            {
                danceTimer -= dt;
                Heading = danceBase + 0.32f * MathF.Sin(time * 20);
                if (danceTimer <= 0) Heading = danceBase;
            }
            else if (!Kind.Smart || SmartMayTwitch())
            {
                twitchTimer -= dt;
                if (twitchTimer <= 0)
                {
                    twitchTimer = 0.7f + rnd.NextSingle() * 1.8f;
                    if (rnd.NextSingle() < 0.45f) Heading += (rnd.NextSingle() - 0.5f) * 0.6f;
                }
            }
            if (stateTimer <= 0)
            {
                if (Kind.Smart) SmartChooseNext();
                else StartTravel();
            }
        }
        else
        {
            if (startle > 0 || goingToNotify || keyHop || (Kind.Smart && SmartNoPause())) burstMoving = true;
            else
            {
                burstTimer -= dt;
                if (burstTimer <= 0)
                {
                    burstMoving = !burstMoving || rnd.NextSingle() < 0.35f;
                    burstTimer = burstMoving ? 0.35f + rnd.NextSingle() * 1.1f : 0.08f + rnd.NextSingle() * 0.35f;
                }
            }
            float d = Dist(X, Y, TargetX, TargetY);
            if (d < 10 * dp || stateTimer <= 0)
            {
                if (Kind.Smart && SmartNextWaypoint()) return;
                Arrive();
            }
        }
    }

    void StartTravel()
    {
        PickTarget();
        BeginTravel();
    }

    void BeginTravel()
    {
        State = Travel;
        burstMoving = true;
        burstTimer = 0.5f + rnd.NextSingle();
        if (Kind.Silk && !keyHop && rnd.NextSingle() < 0.55f)
        {
            Spinneret(p1);
            dragging = true;
            dragX = p1[0];
            dragY = p1[1];
        }
    }

    void Arrive()
    {
        State = Rest;
        float rest = (0.6f + rnd.NextSingle() * 3.2f) / MathF.Sqrt(w.Speed);
        if (rnd.NextSingle() < 0.15f) rest += 3f;
        FinishDragline();
        if (goingToNotify)
        {
            goingToNotify = false;
            notifyTimer = 3.5f;
            rest = 3.8f;
            if (Kind.Smart) Think_("notify");
        }
        else if (keyHop) rest = 0.1f + rnd.NextSingle() * 0.5f;
        else if (Kind.V2 && targetAnchor != null && targetAnchor.Fav)
        {
            danceTimer = 1.4f;
            danceBase = Heading;
            favWord = targetAnchor.Text;
            rest = 4f + rnd.NextSingle() * 3f;
            favTimer = rest;
            lastFavX = targetAnchor.R.MidX;
            lastFavY = targetAnchor.R.MidY;
            lastFavAt = w.Now;
            if (Kind.Smart) Think_("fav", favWord);
        }
        else if (Kind.Silk && rest > 1.6f && rnd.NextSingle() < 0.4f) rest = Math.Max(rest, SpinWeb() + 0.6f);
        if (Kind.Smart) rest = SmartArrive(rest);
        stateTimer = rest;
    }

    void SetTarget(Anchor a)
    {
        targetAnchor = a;
        SetTargetPoint(a.R.MidX, a.R.MidY);
    }

    void SetTargetPoint(float x, float y)
    {
        TargetX = x;
        TargetY = y;
        w.ClampInto(ref TargetX, ref TargetY, Margin());
    }

    void PickTarget()
    {
        float m = Margin() * 1.4f;
        var list = w.Anchors;
        targetAnchor = null;
        stateTimer = 12f;

        if (Kind.KeyHop && w.Ime is SKRect ime && (keyHop || rnd.NextSingle() < 0.85f))
        {
            var a = PickIn(list, ime, keyHop ? 25 * dp : 60 * dp, keyHop ? 200 * dp : 420 * dp);
            if (a != null)
            {
                SetTarget(a);
                lastTrip = Dist(X, Y, TargetX, TargetY);
                return;
            }
        }
        if (Kind.V2 && rnd.NextSingle() < 0.7f)
        {
            var f = PickFav(list, m);
            if (f != null)
            {
                SetTarget(f);
                lastTrip = Dist(X, Y, TargetX, TargetY);
                return;
            }
        }

        float minD = 90 * dp, maxD = rnd.NextSingle() < 0.2f ? 1e9f : 480 * dp;
        float fx0 = MathF.Cos(Heading), fy0 = MathF.Sin(Heading);
        Anchor best = null;
        float total = 0;
        foreach (var a in list)
        {
            float cx = a.R.MidX, cy = a.R.MidY;
            if (!w.Inside(cx, cy, m)) continue;
            float d = Dist(X, Y, cx, cy);
            if (d < minD || d > maxD) continue;
            float weight = Math.Max(0.15f, 1f + 0.8f * ((cx - X) * fx0 + (cy - Y) * fy0) / d);
            if (Crowded(cx, cy, 130 * dp)) weight *= 0.03f;
            if (Kind.Smart) weight *= SmartWeight(a);
            total += weight;
            if (rnd.NextSingle() * total < weight) best = a;
        }
        if (best != null) SetTarget(best);
        else
        {
            for (int tries = 0; tries < 12; tries++)
            {
                float ang = Heading + (rnd.NextSingle() - 0.5f) * 3.2f;
                float d = 120 * dp + rnd.NextSingle() * 300 * dp;
                TargetX = X + MathF.Cos(ang) * d;
                TargetY = Y + MathF.Sin(ang) * d;
                if (w.Inside(TargetX, TargetY, m)) break;
            }
            w.ClampInto(ref TargetX, ref TargetY, m);
        }
        lastTrip = Dist(X, Y, TargetX, TargetY);
    }

    bool Crowded(float px, float py, float radius)
    {
        foreach (var o in w.Spiders)
        {
            if (o == this) continue;
            if (Dist(px, py, o.X, o.Y) < radius) return true;
            if (o.State == Travel && Dist(px, py, o.TargetX, o.TargetY) < radius) return true;
        }
        return false;
    }

    Anchor PickIn(List<Anchor> list, SKRect area, float minD, float maxD)
    {
        Anchor inRange = null, any = null;
        int nRange = 0, nAny = 0;
        foreach (var a in list)
        {
            float cx = a.R.MidX, cy = a.R.MidY;
            if (!area.Contains(cx, cy)) continue;
            nAny++;
            if (rnd.Next(nAny) == 0) any = a;
            float d = Dist(X, Y, cx, cy);
            if (d >= minD && d <= maxD)
            {
                nRange++;
                if (rnd.Next(nRange) == 0) inRange = a;
            }
        }
        return inRange ?? any;
    }

    Anchor PickFav(List<Anchor> list, float m)
    {
        bool recent = w.Now - lastFavAt < 30000;
        Anchor pick = null;
        int n = 0;
        foreach (var a in list)
        {
            if (!a.Fav) continue;
            float cx = a.R.MidX, cy = a.R.MidY;
            if (!w.Inside(cx, cy, m)) continue;
            if (Dist(cx, cy, X, Y) < 40 * dp) continue;
            if (recent && Dist(cx, cy, lastFavX, lastFavY) < 30 * dp) continue;
            if (Crowded(cx, cy, 120 * dp)) continue;
            n++;
            if (rnd.Next(n) == 0) pick = a;
        }
        return pick;
    }

    // ------------------------------------------------------------ Ereignisse
    public void OnTap(float tx, float ty)
    {
        if (State is Rappel or Leap) return;
        if (Kind.Smart && SmartTap(tx, ty)) return;
        float d = Dist(tx, ty, X, Y);
        if (State == Sleep)
        {
            if (d > 220 * dp) return;
            Wake();
        }
        if (d < 170 * dp) Flee(tx, ty);
        else if (d < 600 * dp && rnd.NextSingle() < 0.45f)
        {
            var snap = NearestAnchor(tx, ty, 60 * dp);
            if (snap != null) SetTarget(snap);
            else
            {
                targetAnchor = null;
                SetTargetPoint(tx, ty);
            }
            BeginTravelTo(8f);
        }
    }

    void Flee(float fromX, float fromY)
    {
        float dx = X - fromX, dy = Y - fromY;
        float len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 1)
        {
            double a = rnd.NextDouble() * Math.PI * 2;
            dx = (float)Math.Cos(a);
            dy = (float)Math.Sin(a);
            len = 1;
        }
        float fd = (230 + rnd.NextSingle() * 120) * dp;
        targetAnchor = null;
        SetTargetPoint(X + dx / len * fd, Y + dy / len * fd);
        var snap = NearestAnchor(TargetX, TargetY, 90 * dp);
        if (snap != null) SetTarget(snap);
        startle = 1.4f;
        danceTimer = 0;
        BeginTravelTo(5f);
        if (skin) GlitchJump(0.5f);
    }

    void BeginTravelTo(float timeout)
    {
        if (State != Travel) FinishDragline();
        State = Travel;
        burstMoving = true;
        burstTimer = 0.6f;
        stateTimer = timeout;
        lastTrip = Dist(X, Y, TargetX, TargetY);
        if (Kind.Smart) ClearPath();
    }

    public void OnScroll()
    {
        if (!Kind.Rappel || State is Sleep or Rappel or Leap or Dead || rappelCooldown > 0) return;
        if (rnd.NextSingle() < 0.5f) StartRappel();
    }

    public void OnTyping()
    {
        if (Kind.Smart)
        {
            SmartTyping();
            return;
        }
        if (!Kind.KeyHop || State is Sleep or Rappel || w.Ime == null) return;
        keyHop = true;
        keyHopTimer = 3f;
        if (State == Rest && hopCooldown <= 0)
        {
            stateTimer = Math.Min(stateTimer, 0.05f);
            danceTimer = 0;
            hopCooldown = 0.35f;
        }
    }

    public void OnNotification()
    {
        if (!Kind.V2 || State is Rappel or Leap) return;
        if (State is Sleep or Dead) Wake();
        float m = Margin();
        if (w.Status is SKRect st) SetTargetPoint(st.Left + rnd.NextSingle() * st.Width, st.MidY);
        else SetTargetPoint(m + rnd.NextSingle() * (w.Width - 2 * m), m);
        targetAnchor = null;
        goingToNotify = true;
        danceTimer = 0;
        BeginTravelTo(10f);
    }

    Anchor NearestAnchor(float px, float py, float maxD)
    {
        Anchor best = null;
        float bd = maxD;
        foreach (var a in w.Anchors)
        {
            float d = Dist(px, py, a.R.MidX, a.R.MidY);
            if (d < bd)
            {
                bd = d;
                best = a;
            }
        }
        return best;
    }

    public void RevalidateGrips(List<Anchor> list)
    {
        float tol = 4 * w.Density;
        foreach (var l in Legs)
        {
            if (l.Grip == null) continue;
            Anchor hit = null;
            foreach (var a in list)
                if (l.FootX >= a.R.Left - tol && l.FootX <= a.R.Right + tol
                    && l.FootY >= a.R.Top - tol && l.FootY <= a.R.Bottom + tol)
                {
                    hit = a;
                    break;
                }
            if (hit == null) l.Lost = true; else l.Grip = hit;
        }
    }

    /// <summary>Die Fläche unter ihr hat sich verschoben (z.B. Fenster gezogen): mitfahren.</summary>
    public void Shift(float dx, float dy)
    {
        X += dx;
        Y += dy;
        TargetX += dx;
        TargetY += dy;
        foreach (var l in Legs)
        {
            l.FootX += dx;
            l.FootY += dy;
            l.FromX += dx;
            l.FromY += dy;
            l.ToX += dx;
            l.ToY += dy;
        }
        if (Kind.Smart) ShiftPath(dx, dy);
        foreach (var l in Legs) Solve(l);
    }

    // ------------------------------------------------------------ Bewegung
    float Boost()
    {
        if (startle > 0) return 2.4f;
        if (goingToNotify) return 1.5f;
        if (keyHop) return 1.3f;
        if (Kind.Smart) return SmartBoost();
        return 1f;
    }

    void Move(float dt)
    {
        float dvx = 0, dvy = 0;
        float boost = Boost();
        if (State == Travel)
        {
            float dx = TargetX - X, dy = TargetY - Y;
            float d = MathF.Sqrt(dx * dx + dy * dy);
            float diff = Wrap(MathF.Atan2(dy, dx) - Heading);
            float maxSpeed = 175 * dp * w.Speed * boost;
            float s = burstMoving ? maxSpeed * Math.Min(1f, d / (70 * dp)) : 0;
            s *= Clamp(1.4f - Math.Abs(diff) / 1.6f, 0.15f, 1f);
            if (d > 0.001f)
            {
                dvx = dx / d * s;
                dvy = dy / d * s;
            }
            float turn = 3.6f * w.Speed * (startle > 0 ? 2f : 1f) * dt;
            Heading += Clamp(diff, -turn, turn);
        }
        float stretch = 0;
        foreach (var l in Legs)
        {
            if (l.Stepping) continue;
            ToWorld(l.HipAlong, l.HipSide, p1);
            stretch = Math.Max(stretch, Dist(p1[0], p1[1], l.FootX, l.FootY) / Reach(l));
        }
        float brake = stretch > 1.05f ? 0.35f : 1f;
        float minGap = 95 * dp;
        foreach (var o in w.Spiders)
        {
            if (o == this || o.State is Rappel or Leap) continue;
            if (Kind.Smart && SmartIgnoreGap(o)) continue;
            float ox = X - o.X, oy = Y - o.Y;
            float od = MathF.Sqrt(ox * ox + oy * oy);
            if (od > 0.001f && od < minGap)
            {
                float push = (minGap - od) / minGap * 140 * dp * w.Speed;
                dvx += ox / od * push;
                dvy += oy / od * push;
            }
        }
        float k = Math.Min(1f, 9f * dt);
        Vx += (dvx * brake - Vx) * k;
        Vy += (dvy * brake - Vy) * k;
        X += Vx * dt;
        Y += Vy * dt;
        w.ClampInto(ref X, ref Y, Margin());
        Heading = Wrap(Heading);
    }

    void StepLegs(float dt)
    {
        float stepDur = Clamp(0.15f / MathF.Sqrt(w.Speed * Boost()), 0.06f, 0.26f);
        float lead = stepDur * 1.2f + 0.04f;

        int active = 0;
        foreach (var l in Legs)
        {
            if (!l.Stepping) continue;
            l.T += dt / stepDur;
            if (l.T >= 1f)
            {
                l.T = 1f;
                l.Stepping = false;
                l.FootX = l.ToX;
                l.FootY = l.ToY;
                l.Grip = l.PendingGrip;
                l.Lost = false;
            }
            else
            {
                float e = Smooth(l.T);
                l.FootX = l.FromX + (l.ToX - l.FromX) * e;
                l.FootY = l.FromY + (l.ToY - l.FromY) * e;
                active++;
            }
            l.Lift = l.Stepping ? MathF.Sin(MathF.PI * l.T) : 0f;
        }

        for (int pass = 0; pass < 8 && active < 4; pass++)
        {
            Leg pick = null;
            float bestErr = 0;
            foreach (var l in Legs)
            {
                if (l.Stepping || NeighbourStepping(l)) continue;
                ToWorld(l.RestAlong, l.RestSide, p1);
                float err = Dist(l.FootX, l.FootY, p1[0] + Vx * lead, p1[1] + Vy * lead);
                ToWorld(l.HipAlong, l.HipSide, p2);
                float reach = Reach(l);
                if (Dist(p2[0], p2[1], l.FootX, l.FootY) > reach * 0.97f) err += reach;
                if (l.Lost) err += reach;
                if (err > 0.30f * reach && err > bestErr)
                {
                    bestErr = err;
                    pick = l;
                }
            }
            if (pick == null) break;
            StartStep(pick, lead);
            active++;
        }

        if (State == Rest && active == 0)
        {
            regripTimer -= dt;
            if (regripTimer <= 0)
            {
                regripTimer = 0.18f + rnd.NextSingle() * 0.35f;
                var l = Legs[rnd.Next(8)];
                if (l.Grip == null && !NeighbourStepping(l))
                {
                    ToWorld(l.RestAlong, l.RestSide, p1);
                    ToWorld(l.HipAlong, l.HipSide, p2);
                    var outp = new float[2];
                    var g = FindGrip(l, p1[0], p1[1], p2[0], p2[1], outp);
                    if (g != null) BeginStep(l, outp[0], outp[1], g);
                }
            }
        }
    }

    bool NeighbourStepping(Leg l)
    {
        foreach (var o in Legs)
        {
            if (o == l || !o.Stepping) continue;
            if ((o.Side == l.Side && Math.Abs(o.Index - l.Index) == 1) || (o.Side != l.Side && o.Index == l.Index))
                return true;
        }
        return false;
    }

    void StartStep(Leg l, float lead)
    {
        ToWorld(l.RestAlong, l.RestSide, p1);
        float tx = p1[0] + Vx * lead, ty = p1[1] + Vy * lead;
        ToWorld(l.HipAlong, l.HipSide, p2);
        var outp = new float[2];
        var g = FindGrip(l, tx, ty, p2[0] + Vx * lead, p2[1] + Vy * lead, outp);
        if (g != null)
        {
            tx = outp[0];
            ty = outp[1];
        }
        else
        {
            tx += (rnd.NextSingle() - 0.5f) * 8 * dp;
            ty += (rnd.NextSingle() - 0.5f) * 8 * dp;
        }
        BeginStep(l, tx, ty, g);
    }

    static void BeginStep(Leg l, float tx, float ty, Anchor g)
    {
        l.FromX = l.FootX;
        l.FromY = l.FootY;
        l.ToX = tx;
        l.ToY = ty;
        l.PendingGrip = g;
        l.Grip = null;
        l.T = 0;
        l.Stepping = true;
    }

    Anchor FindGrip(Leg self, float dx, float dy, float hx, float hy, float[] outp)
    {
        float reach = Reach(self);
        float grabRadius = 0.55f * reach;
        float small = 22 * dp;
        float crowd = 9 * dp;
        Anchor best = null;
        float bestScore = float.MaxValue;
        foreach (var an in w.Anchors)
        {
            var a = an.R;
            if (a.Right < dx - grabRadius || a.Left > dx + grabRadius
                || a.Bottom < dy - grabRadius || a.Top > dy + grabRadius) continue;
            float cx, cy;
            if (a.Width < small && a.Height < small)
            {
                cx = a.MidX;
                cy = a.MidY;
            }
            else
            {
                float ix = Math.Min(3 * w.Density, a.Width / 2), iy = Math.Min(3 * w.Density, a.Height / 2);
                cx = Clamp(dx, a.Left + ix, a.Right - ix);
                cy = Clamp(dy, a.Top + iy, a.Bottom - iy);
            }
            float d = Dist(cx, cy, dx, dy);
            if (d > grabRadius) continue;
            float hd = Dist(cx, cy, hx, hy);
            if (hd > reach * 0.93f || hd < reach * 0.25f) continue;
            float score = d;
            foreach (var o in Legs)
            {
                if (o == self) continue;
                float ox = o.Stepping ? o.ToX : o.FootX, oy = o.Stepping ? o.ToY : o.FootY;
                if (Dist(ox, oy, cx, cy) < crowd) score += grabRadius * 0.7f;
            }
            if (score < bestScore)
            {
                bestScore = score;
                best = an;
                outp[0] = cx;
                outp[1] = cy;
            }
        }
        return best;
    }

    // ------------------------------------------------------------ V2: Fäden
    void Spinneret(float[] o) => ToWorld(-RearDp * dp, 0, o);

    void FinishDragline()
    {
        if (!dragging) return;
        dragging = false;
        Spinneret(p1);
        w.AddSilk(dragX, dragY, p1[0], p1[1], 0, 0, 24f);
    }

    float SpinWeb()
    {
        float rmin = 45 * dp, rmax = 170 * dp;
        var px = new float[8];
        var py = new float[8];
        var pd = new float[8];
        var has = new bool[8];
        foreach (var an in w.Anchors)
        {
            var a = an.R;
            float cx = Clamp(X, a.Left, a.Right), cy = Clamp(Y, a.Top, a.Bottom);
            float d = Dist(cx, cy, X, Y);
            if (d < rmin || d > rmax) continue;
            double ang = Math.Atan2(cy - Y, cx - X);
            int s = (int)((ang + Math.PI) / (Math.PI * 2) * 8) % 8;
            if (!has[s] || d < pd[s])
            {
                has[s] = true;
                px[s] = cx;
                py[s] = cy;
                pd[s] = d;
            }
        }
        if (has.Count(b => b) < 3) return 0;
        float delay = 0, step = 0.22f, grow = 0.28f, life = 30f;
        for (int s = 0; s < 8; s++)
        {
            if (!has[s]) continue;
            w.AddSilk(X, Y, px[s], py[s], delay, grow, life);
            delay += step;
        }
        foreach (float frac in new[] { 0.5f, 0.8f })
            for (int s = 0; s < 8; s++)
            {
                int n = (s + 1) % 8;
                if (!has[s] || !has[n]) continue;
                w.AddSilk(X + (px[s] - X) * frac, Y + (py[s] - Y) * frac,
                    X + (px[n] - X) * frac, Y + (py[n] - Y) * frac, delay, 0.2f, life);
                delay += 0.12f;
            }
        return delay + 0.3f;
    }

    // ------------------------------------------------------------ V2: Abseilen
    void StartRappel()
    {
        Spinneret(p1);
        var area = w.AreaAt(X, Y);
        float space = area.Bottom - Margin() - p1[1] - 30 * dp;
        float len = Math.Min(space, (150 + rnd.NextSingle() * 170) * dp);
        if (len < 70 * dp) return;
        FinishDragline();
        ropeX = p1[0];
        ropeY = p1[1];
        ropeMax = ropeLen = len;
        ext = 0;
        extV = 0;
        rappelT = 0;
        swingAmp = (rnd.Next(2) == 0 ? -1 : 1) * (12 + rnd.NextSingle() * 26) * dp;
        State = Rappel;
        Vx = Vy = 0;
        danceTimer = 0;
        rappelCooldown = 10f;
        foreach (var l in Legs)
        {
            l.Stepping = false;
            l.Grip = null;
            l.PendingGrip = null;
        }
    }

    void DoRappel(float dt)
    {
        rappelT += dt;
        const float climbStart = 2.3f;
        if (rappelT > climbStart) ropeLen = Math.Max(ropeMax * 0.5f, ropeLen - 110 * dp * dt);
        float acc = 2400 * dp;
        if (ext > ropeLen) acc -= 70f * (ext - ropeLen) + 7f * extV;
        extV += acc * dt;
        ext += extV * dt;
        if (ext < 0)
        {
            ext = 0;
            extV = 0;
        }
        float sx = swingAmp * MathF.Sin(rappelT * 3.4f) * MathF.Exp(-rappelT * 0.7f);
        float want = MathF.PI / 2 + 0.15f * MathF.Sin(rappelT * 2.1f);
        Heading = Wrap(Heading + Wrap(want - Heading) * Math.Min(1f, 8f * dt));
        float fx0 = MathF.Cos(Heading), fy0 = MathF.Sin(Heading);
        float rx = ropeX + sx, ry = ropeY + ext;
        X = rx + fx0 * RearDp * dp;
        Y = ry + fy0 * RearDp * dp;
        FlailLegs(dt);
        float end = climbStart + ropeMax * 0.5f / (110 * dp) + 0.6f;
        if (rappelT > end)
        {
            Spinneret(p1);
            if (Kind.Silk) w.AddSilk(ropeX, ropeY, p1[0], p1[1], 0, 0, 18f);
            State = Rest;
            stateTimer = 0.8f + rnd.NextSingle();
            foreach (var l in Legs)
            {
                l.Lift = 0;
                l.Lost = true;
            }
        }
    }

    /// <summary>Beine angezogen in der Luft zappeln lassen (Abseilen, Sprung).</summary>
    void FlailLegs(float dt, float tuck = 0.5f)
    {
        float k = 1f - MathF.Exp(-16f * dt);
        foreach (var l in Legs)
        {
            float along = l.RestAlong * tuck + MathF.Sin(time * 11 + l.Index * 1.7f + l.Side) * 5 * dp;
            float side = l.RestSide * (tuck + 0.05f) + MathF.Cos(time * 9 + l.Index) * 4 * dp;
            ToWorld(along, side, p1);
            l.FootX += (p1[0] - l.FootX) * k;
            l.FootY += (p1[1] - l.FootY) * k;
            l.Lift = 0.6f;
            l.Stepping = false;
            l.Grip = null;
        }
    }

    // ------------------------------------------------------------ Schlafen
    void EnterSleep()
    {
        FinishDragline();
        State = Sleep;
        curl = 0;
        Vx = Vy = 0;
        sleptAt = w.LastUserActivity;
        BeginCurl();
        if (Kind.Smart) Think_("sleep");
    }

    void BeginCurl()
    {
        foreach (var l in Legs)
        {
            l.Stepping = false;
            l.Grip = null;
            l.PendingGrip = null;
            l.FromX = l.FootX;
            l.FromY = l.FootY;
            l.Lift = 0;
        }
    }

    void CurlLegs(float dt, float amount)
    {
        curl = Math.Min(1f, curl + dt / 1.1f);
        float e = Smooth(curl);
        foreach (var l in Legs)
        {
            ToWorld(l.RestAlong * amount, l.RestSide * (amount + 0.05f), p1);
            l.FootX = l.FromX + (p1[0] - l.FromX) * e;
            l.FootY = l.FromY + (p1[1] - l.FromY) * e;
        }
    }

    void DoSleep(float dt)
    {
        CurlLegs(dt, 0.45f);
        if (Kind.Smart)
        {
            if (SmartShouldWake()) Wake();
        }
        else if (w.LastUserActivity != sleptAt) Wake();
    }

    void Wake()
    {
        if (State is not (Sleep or Dead)) return;
        bool wasSleep = State == Sleep;
        State = Rest;
        stateTimer = 0.8f + rnd.NextSingle() * 0.8f;
        Heading += (rnd.NextSingle() - 0.5f) * 0.5f;
        foreach (var l in Legs) l.Lost = true;
        if (Kind.Smart && wasSleep) Think_("wake");
    }

    // ------------------------------------------------------------ Shade / Glitch
    void UpdateColor(float dt)
    {
        lumTimer -= dt;
        if (lumTimer <= 0)
        {
            lumTimer = 0.4f;
            float lum = w.LumAround(X, Y, 120 * dp);
            if (lum >= 0)
            {
                if (lum < 0.36f) wantLight = true;
                else if (lum > 0.56f) wantLight = false;
            }
            else wantLight = w.SystemDark;
        }
        float t = wantLight ? 1 : 0;
        lightMix += Clamp(t - lightMix, -dt * 2.5f, dt * 2.5f);
    }

    public void SetLightMix(float m)
    {
        lightMix = m;
        wantLight = m > 0.5f;
    }

    public bool Glitching() => skin && fx != null && fx.Active;

    void UpdateGlitch(float dt)
    {
        if (fx.Update(dt, State == Sleep)) RebuildNoise();
        if (State == Travel)
        {
            glitchHopTimer -= dt;
            if (glitchHopTimer <= 0)
            {
                glitchHopTimer = 2.5f + rnd.NextSingle() * 4f;
                if (Dist(X, Y, TargetX, TargetY) > 130 * dp && rnd.NextSingle() < 0.6f) GlitchJump(0.45f);
            }
        }
    }

    void GlitchJump(float frac)
    {
        if (fx == null) return;
        float dx = (TargetX - X) * frac, dy = (TargetY - Y) * frac;
        float len = MathF.Sqrt(dx * dx + dy * dy), max = 110 * dp;
        if (len > max)
        {
            dx *= max / len;
            dy *= max / len;
        }
        float nx = X + dx, ny = Y + dy;
        w.ClampInto(ref nx, ref ny, Margin());
        dx = nx - X;
        dy = ny - Y;
        Shift(dx, dy);
        TargetX -= dx;
        TargetY -= dy;
        foreach (var l in Legs)
        {
            l.Grip = null;
            l.PendingGrip = null;
            l.Lost = true;
        }
        RebuildNoise();
        fx.Trigger(true);
    }

    void RebuildNoise()
    {
        const int n = 10;
        noise ??= new SKBitmap(n, n, SKColorType.Bgra8888, SKAlphaType.Premul);
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
            {
                float v = grnd.NextSingle();
                SKColor c = v < 0.55f ? Ink : v < 0.8f ? new SKColor(0xFF2B2B2B) : v < 0.93f ? new SKColor(0xFF4A4A4A)
                    : v < 0.985f ? new SKColor(0xFFE8E8E8) : Pink;
                noise.SetPixel(i, j, c);
            }
        ApplyNoiseShader();
    }

    void ApplyNoiseShader()
    {
        float px = Math.Max(1f, 2.2f * dp);
        noiseShader?.Dispose();
        noiseShader = SKShader.CreateBitmap(noise, SKShaderTileMode.Repeat, SKShaderTileMode.Repeat,
            SKMatrix.CreateScale(px, px));
    }

    // ------------------------------------------------------------ IK
    void Solve(Leg l)
    {
        ToWorld(l.HipAlong, l.HipSide, p1);
        l.HipX = p1[0];
        l.HipY = p1[1];
        float sx = l.HipX, sy = l.HipY;
        if (l.C > 0)
        {
            float ox = l.HipX - X, oy = l.HipY - Y;
            float ol = MathF.Sqrt(ox * ox + oy * oy);
            float fx0 = l.FootX - l.HipX, fy0 = l.FootY - l.HipY;
            float fl = MathF.Sqrt(fx0 * fx0 + fy0 * fy0);
            float ddx = (ol > 0 ? ox / ol : 0) + (fl > 0 ? fx0 / fl : 0);
            float ddy = (ol > 0 ? oy / ol : 0) + (fl > 0 ? fy0 / fl : 0);
            float dl = MathF.Sqrt(ddx * ddx + ddy * ddy);
            if (dl > 0.001f)
            {
                l.CoxX = l.HipX + ddx / dl * l.C;
                l.CoxY = l.HipY + ddy / dl * l.C;
            }
            else
            {
                l.CoxX = l.HipX;
                l.CoxY = l.HipY;
            }
            sx = l.CoxX;
            sy = l.CoxY;
        }
        float dx = l.FootX - sx, dy = l.FootY - sy;
        float d = MathF.Sqrt(dx * dx + dy * dy);
        if (d < 0.001f)
        {
            l.KneeX = sx;
            l.KneeY = sy;
            return;
        }
        float a = l.A, b = l.B;
        float dc = Clamp(d, Math.Abs(a - b) + 0.01f, a + b - 0.01f);
        float cosA = (a * a + dc * dc - b * b) / (2 * a * dc);
        float sinA = MathF.Sqrt(Math.Max(0, 1 - cosA * cosA));
        float ux = dx / d, uy = dy / d;
        float nx = -uy, ny = ux;
        float k1x = sx + (ux * cosA + nx * sinA) * a, k1y = sy + (uy * cosA + ny * sinA) * a;
        float k2x = sx + (ux * cosA - nx * sinA) * a, k2y = sy + (uy * cosA - ny * sinA) * a;
        float d1 = Dist(k1x, k1y, X, Y), d2 = Dist(k2x, k2y, X, Y);
        if (l.Bend > 0 && d2 > d1 + 2 * dp) l.Bend = -1;
        else if (l.Bend < 0 && d1 > d2 + 2 * dp) l.Bend = 1;
        l.KneeX = l.Bend > 0 ? k1x : k2x;
        l.KneeY = l.Bend > 0 ? k1y : k2y;
        if (l.Lift > 0)
        {
            float ox = l.KneeX - X, oy = l.KneeY - Y;
            float od = MathF.Sqrt(ox * ox + oy * oy);
            if (od > 0.001f)
            {
                l.KneeX += ox / od * l.Lift * 5 * dp;
                l.KneeY += oy / od * l.Lift * 5 * dp;
            }
        }
    }

    // ------------------------------------------------------------ Zeichnen
    public void Draw(SKCanvas c)
    {
        var ink = Kind.Adaptive ? Lerp(Ink, Light, lightMix) : Ink;

        if (w.Hud && State is not (Sleep or Rappel or Leap or Dead)) DrawHud(c);
        if (dragging)
        {
            Spinneret(p1);
            c.DrawLine(dragX, dragY, p1[0], p1[1], silk);
        }
        if (State == Rappel)
        {
            Spinneret(p1);
            c.DrawLine(ropeX, ropeY, p1[0], p1[1], silk);
        }

        float hover = State == Rappel ? 3.2f : 1f;
        float lift = Kind.Smart ? SmartLift() : 0;
        hover += lift * 4f;
        DrawShadow(c, hover);

        c.Save();
        if (lift > 0)
        {
            // im Sprung: etwas größer = näher an dir
            float s = 1f + lift * 0.18f;
            c.Translate(X, Y);
            c.Scale(s, s);
            c.Translate(-X, -Y);
        }
        if (Glitching())
        {
            fx.Draw(c, fc => DrawMain(fc, ink), X, Y, 140 * dp, dp);
        }
        else
        {
            if (skin)
            {
                DrawFigure(c, new SKColor(0x9900E5FF), -1.6f * dp, 0);
                DrawFigure(c, new SKColor(0x99FF2D95), 1.6f * dp, 0);
            }
            DrawMain(c, ink);
        }
        c.Restore();

        if (State == Sleep) DrawZzz(c);
        if (notifyTimer > 0) DrawPing(c);
        if (w.ShowLabel) DrawLabel(c);
        if (Kind.Smart) SmartDraw(c);
    }

    void DrawShadow(SKCanvas c, float hover)
    {
        float baseA = Kind.Adaptive ? 0x2E + (0x12 - 0x2E) * lightMix : 0x2E;
        var col = new SKColor(0, 0, 0, (byte)baseA);
        shadow.Color = col;
        shadowStroke.Color = col;
        float sx = 1.6f * dp * hover, sy = 2.6f * dp * hover;
        foreach (var l in Legs)
        {
            float lx = sx * (1 + l.Lift * 2.5f), ly = sy * (1 + l.Lift * 2.5f);
            float ax = l.C > 0 ? l.CoxX : l.HipX, ay = l.C > 0 ? l.CoxY : l.HipY;
            c.DrawLine(ax + sx, ay + sy, l.KneeX + sx * 1.6f, l.KneeY + sy * 1.6f, shadowStroke);
            c.DrawLine(l.KneeX + sx * 1.6f, l.KneeY + sy * 1.6f, l.FootX + lx, l.FootY + ly, shadowStroke);
        }
        c.Save();
        c.Translate(X + sx * 1.3f, Y + sy * 1.3f);
        c.RotateRadians(Heading);
        DrawBody(c, shadow);
        c.Restore();
    }

    void DrawFigure(SKCanvas c, SKColor color, float ox, float oy)
    {
        figStroke.Color = color;
        figFill.Color = color;
        c.Save();
        c.Translate(ox, oy);
        foreach (var l in Legs)
        {
            if (l.C > 0) c.DrawLine(l.HipX, l.HipY, l.CoxX, l.CoxY, figStroke);
            float ax = l.C > 0 ? l.CoxX : l.HipX, ay = l.C > 0 ? l.CoxY : l.HipY;
            c.DrawLine(ax, ay, l.KneeX, l.KneeY, figStroke);
            c.DrawLine(l.KneeX, l.KneeY, l.FootX, l.FootY, figStroke);
        }
        c.Translate(X, Y);
        c.RotateRadians(Heading);
        DrawBody(c, figFill);
        c.Restore();
    }

    void DrawMain(SKCanvas c, SKColor ink)
    {
        femur.Color = ink;
        tibia.Color = ink;
        fill.Color = ink;
        fill.Shader = skin ? noiseShader : null;
        footStroke.Color = ink;
        footFill.Color = Kind.Adaptive ? Lerp(SKColors.White, Ink, lightMix) : SKColors.White;

        foreach (var l in Legs)
        {
            if (l.C > 0) c.DrawLine(l.HipX, l.HipY, l.CoxX, l.CoxY, femur);
            float ax = l.C > 0 ? l.CoxX : l.HipX, ay = l.C > 0 ? l.CoxY : l.HipY;
            c.DrawLine(ax, ay, l.KneeX, l.KneeY, femur);
            c.DrawLine(l.KneeX, l.KneeY, l.FootX, l.FootY, tibia);
        }
        c.Save();
        c.Translate(X, Y);
        c.RotateRadians(Heading);
        if (State == Sleep)
        {
            float s = 1f + 0.04f * MathF.Sin(time * 2.2f);
            c.Scale(s, s);
        }
        DrawBody(c, fill);
        fill.Shader = null;
        if (State == Dead)
        {
            // Augen als X
            using var xp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.4f * dp, Color = Pink };
            foreach (float s in new[] { -3.5f, 3.5f })
            {
                c.DrawLine(14 * dp, (s - 1.8f) * dp, 17.6f * dp, (s + 1.8f) * dp, xp);
                c.DrawLine(14 * dp, (s + 1.8f) * dp, 17.6f * dp, (s - 1.8f) * dp, xp);
            }
        }
        else c.DrawCircle(-6 * dp, 3 * dp, 2.8f * dp, joint);
        c.Restore();

        float jr = 3.1f * dp;
        foreach (var l in Legs)
        {
            DrawJoint(c, l.HipX, l.HipY, jr);
            if (l.C > 0) DrawJoint(c, l.CoxX, l.CoxY, jr * 0.9f);
            DrawJoint(c, l.KneeX, l.KneeY, jr);
            float half = 3.6f * dp * (1 + 0.45f * l.Lift);
            var r = new SKRect(l.FootX - half, l.FootY - half, l.FootX + half, l.FootY + half);
            c.DrawRect(r, footFill);
            c.DrawRect(r, footStroke);
        }
    }

    void DrawJoint(SKCanvas c, float jx, float jy, float rad)
    {
        if (skin) c.DrawRect(new SKRect(jx - rad, jy - rad, jx + rad, jy + rad), joint);
        else c.DrawCircle(jx, jy, rad, joint);
    }

    void DrawBody(SKCanvas c, SKPaint p)
    {
        float rad = skin ? 0 : 2.5f * dp;
        c.DrawRoundRect(new SKRect(-12 * dp, -12 * dp, 14 * dp, 12 * dp), rad, rad, p);
        c.DrawRoundRect(new SKRect(13 * dp, -7 * dp, 19 * dp, 7 * dp), rad, rad, p);
        c.DrawRoundRect(new SKRect(-RearDp * dp, -5 * dp, -11 * dp, 5 * dp), rad, rad, p);
    }

    void DrawHud(SKCanvas c)
    {
        Anchor last = null;
        float pad = 1.5f * w.Density;
        foreach (var l in Legs)
        {
            var g = l.Stepping ? l.PendingGrip : l.Grip;
            if (g == null || g == last) continue;
            last = g;
            var col = g.Fav && Kind.V2 ? Pink : Blue;
            hud.Color = col.WithAlpha((byte)(l.Stepping ? 70 * l.T : 110));
            c.DrawRect(new SKRect(g.R.Left - pad, g.R.Top - pad, g.R.Right + pad, g.R.Bottom + pad), hud);
        }
    }

    void DrawZzz(SKCanvas c)
    {
        using var f = new SKFont(Fonts.MonoBold, 10 * w.Density);
        using var p = new SKPaint { IsAntialias = true };
        for (int k = 0; k < 3; k++)
        {
            float ph = (time * 0.45f + k / 3f) % 1f;
            float zx = X + (10 + ph * 22) * dp + MathF.Sin(ph * 6) * 3 * dp;
            float zy = Y - (16 + ph * 42) * dp;
            f.Size = (10 + ph * 8) * w.Density;
            p.Color = Blue.WithAlpha((byte)(255 * MathF.Sin(ph * MathF.PI)));
            c.DrawText(k % 2 == 0 ? "z" : "Z", zx, zy, f, p);
        }
    }

    void DrawPing(SKCanvas c)
    {
        if (((int)(time * 4)) % 2 == 1) return;
        float s = 8 * w.Density;
        float bx = X + 16 * dp, by = Y - 30 * dp;
        c.DrawRect(new SKRect(bx - s, by - s, bx + s, by + s), labelBg);
        using var f = new SKFont(Fonts.MonoBold, 13 * w.Density);
        float tw = f.MeasureText("!");
        c.DrawText("!", bx - tw / 2, by + 4.5f * w.Density, f, labelText);
    }

    void DrawLabel(SKCanvas c)
    {
        string l1 = Kind.Label;
        string l2;
        string smart = Kind.Smart ? SmartLabel() : null;
        if (State == Sleep) l2 = "zzz";
        else if (State == Rappel) l2 = "↓ " + MathF.Round(ext) + " px";
        else if (smart != null) l2 = smart;
        else if (notifyTimer > 0) l2 = "PING!";
        else if (favTimer > 0 && favWord != null) l2 = "♥ " + favWord.ToUpperInvariant();
        else if (keyHop) l2 = "tap tap";
        else l2 = MathF.Round(State == Travel ? Dist(X, Y, TargetX, TargetY) : lastTrip) + " px";
        Random gr = Glitching() ? fx.StepRandom(7) : null;
        if (gr != null)
        {
            l1 = Scramble(l1, gr);
            l2 = Scramble(l2, gr);
        }
        float pad = 4 * w.Density;
        float lh = labelFont.Size * 1.15f;
        float tw = Math.Max(Fonts.Measure(l1, labelFont), Fonts.Measure(l2, labelFont)) + pad * 2;
        float h = lh * 2 + pad * 1.4f;
        var area = w.AreaAt(X, Y);
        float lx = X + 30 * dp, ly = Y - 12 * dp - h / 2;
        if (lx + tw > area.Right - 4 * w.Density) lx = X - 30 * dp - tw;
        ly = Clamp(ly, area.Top + 4 * w.Density, area.Bottom - h - 4 * w.Density);
        if (gr != null)
        {
            lx += (gr.NextSingle() - 0.5f) * 14 * dp;
            SKColor[] bgs = { Blue, Blue, new(0xFFFF2D95), new(0xFF00B8D4), new(0xFF0E0E0E) };
            float sh = (2 + gr.NextSingle() * 4) * dp;
            labelBg.Color = gr.Next(2) == 0 ? new SKColor(0xFF00E5FF) : new SKColor(0xFFFF2D95);
            c.DrawRect(new SKRect(lx + sh, ly - sh * 0.4f, lx + tw + sh, ly + h - sh * 0.4f), labelBg);
            labelBg.Color = bgs[gr.Next(bgs.Length)];
        }
        c.DrawRect(new SKRect(lx, ly, lx + tw, ly + h), labelBg);
        labelBg.Color = Blue;
        Fonts.Draw(c, l1, lx + pad, ly + pad * 0.6f + lh * 0.85f, labelFont, labelText);
        Fonts.Draw(c, l2, lx + pad, ly + pad * 0.6f + lh * 1.85f, labelFont, labelText);
    }

    static string Scramble(string s, Random g)
    {
        const string glyphs = "#@%&$/\\_01<>";
        var ch = s.ToCharArray();
        for (int i = 0; i < ch.Length; i++)
            if (ch[i] != ' ' && g.NextSingle() < 0.25f) ch[i] = glyphs[g.Next(glyphs.Length)];
        return new string(ch);
    }

    // ------------------------------------------------------------ Mathe
    void ToWorld(float along, float side, float[] o)
    {
        float fx0 = MathF.Cos(Heading), fy0 = MathF.Sin(Heading);
        o[0] = X + fx0 * along - fy0 * side;
        o[1] = Y + fy0 * along + fx0 * side;
    }

    public static float Dist(float ax, float ay, float bx, float by)
    {
        float dx = ax - bx, dy = ay - by;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    public static float Clamp(float v, float lo, float hi)
    {
        if (hi < lo) return (lo + hi) / 2;
        return v < lo ? lo : (v > hi ? hi : v);
    }

    static float Smooth(float t) => t * t * (3 - 2 * t);

    static float Wrap(float a)
    {
        while (a > MathF.PI) a -= 2 * MathF.PI;
        while (a < -MathF.PI) a += 2 * MathF.PI;
        return a;
    }

    static SKColor Lerp(SKColor a, SKColor b, float t) => new(
        (byte)(a.Red + (b.Red - a.Red) * t), (byte)(a.Green + (b.Green - a.Green) * t),
        (byte)(a.Blue + (b.Blue - a.Blue) * t), (byte)(a.Alpha + (b.Alpha - a.Alpha) * t));
}
