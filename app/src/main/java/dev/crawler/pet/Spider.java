package dev.crawler.pet;

import android.graphics.Bitmap;
import android.graphics.BitmapShader;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Matrix;
import android.graphics.Paint;
import android.graphics.RectF;
import android.graphics.Shader;
import android.graphics.Typeface;
import android.os.SystemClock;

import java.util.List;
import java.util.Locale;
import java.util.Random;

/**
 * Eine Spinne: Körper + acht Beine mit inverser Kinematik, deren Füße sich an Wörtern,
 * Icons und Tasten festhalten. Was sie zusätzlich kann, hängt von ihrer {@link SpiderKind} ab.
 */
final class Spider {
    static final int REST = 0, TRAVEL = 1, RAPPEL = 2, SLEEP = 3;

    private static final int PINK = 0xFFFF4F7B;
    private static final int INK = 0xFF0E0E0E;
    private static final int LIGHT = 0xFFF2F2F2;
    private static final int BLUE = 0xFF1F45FF;
    private static final float REAR = 22; // Spinnwarze hinten am Körper (dp)

    static final class Leg {
        int side, index;
        float hipAlong, hipSide, restAlong, restSide, a, b, c;
        float footX, footY, fromX, fromY, toX, toY, t, lift;
        boolean stepping, lost;
        Anchor grip, pendingGrip;
        int bend = 1;
        float hipX, hipY, coxX, coxY, kneeX, kneeY;
    }

    final SpiderKind kind;
    private final World w;
    final Leg[] legs = new Leg[8];
    private final Random rnd = new Random();
    private float dp;

    float x, y, vx, vy, heading;
    int state = REST;
    private float stateTimer = 1f, burstTimer, regripTimer, twitchTimer = 1f;
    private boolean burstMoving = true;
    float targetX, targetY;
    private float lastTrip;
    private Anchor targetAnchor;
    private float time;

    // Launen
    private float startle, hopCooldown, keyHopTimer, notifyTimer, danceTimer, danceBase, favTimer;
    private float rappelCooldown;
    private boolean goingToNotify, keyHop, hadIme;
    private String favWord;
    private float lastFavX = -1e9f, lastFavY = -1e9f;
    private long lastFavAt;

    // Abseilen
    private float ropeX, ropeY, ropeLen, ropeMax, ext, extV, rappelT, swingAmp;
    // Schlafen
    private float curl;
    private long sleptAt;
    // Faden hinter sich herziehen
    private boolean dragging;
    private float dragX, dragY;
    // V3 Farbe
    private float lightMix, lumTimer;
    private boolean wantLight;
    // V2 Glitch
    private final GlitchFx fx;
    private float glitchHopTimer = 3f;
    private final Random grnd = new Random();
    private Bitmap noise;
    private BitmapShader noiseShader;

    private final Paint femur = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint tibia = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint fill = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint joint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint footFill = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint footStroke = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint figStroke = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint figFill = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint shadow = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint shadowStroke = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint hud = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint silk = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint labelBg = new Paint();
    private final Paint labelText = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final RectF r = new RectF();
    private final float[] p1 = new float[2], p2 = new float[2];

    Spider(SpiderKind kind, World world) {
        this.kind = kind;
        this.w = world;
        for (int i = 0; i < 8; i++) {
            Leg l = new Leg();
            l.side = i < 4 ? -1 : 1;
            l.index = i % 4;
            l.bend = l.side;
            legs[i] = l;
        }
        fx = kind.glitch ? new GlitchFx(world.density) : null;
        Paint.Cap cap = kind.glitch ? Paint.Cap.SQUARE : Paint.Cap.ROUND;
        for (Paint p : new Paint[]{femur, tibia, figStroke, shadowStroke}) {
            p.setStyle(Paint.Style.STROKE);
            p.setStrokeCap(cap);
        }
        femur.setColor(INK);
        tibia.setColor(INK);
        fill.setColor(INK);
        joint.setColor(PINK);
        footFill.setColor(Color.WHITE);
        footStroke.setStyle(Paint.Style.STROKE);
        footStroke.setColor(INK);
        hud.setStyle(Paint.Style.STROKE);
        silk.setStyle(Paint.Style.STROKE);
        silk.setColor(0xFF9C9C9C);
        labelBg.setColor(BLUE);
        labelText.setColor(Color.WHITE);
        labelText.setTypeface(Typeface.create(Typeface.MONOSPACE, Typeface.BOLD));
        shadow.setColor(0x2E000000);
        shadowStroke.setColor(0x2E000000);
        if (kind.glitch) rebuildNoise();
        geometry();
    }

    // ------------------------------------------------------------ Aufbau
    void geometry() {
        dp = w.density * w.scale;
        float[] hipAlong = {10, 4, -2, -8};
        float[] restAng = {38, 78, 112, 148};
        float[] restRad = {80, 68, 66, 82};
        float[] segA = {50, 42, 40, 52};
        float[] segB = {54, 46, 46, 56};
        for (Leg l : legs) {
            int i = l.index;
            l.hipAlong = hipAlong[i] * dp;
            l.hipSide = l.side * 12 * dp;
            double ang = Math.toRadians(restAng[i]);
            l.restAlong = (float) Math.cos(ang) * restRad[i] * dp;
            l.restSide = l.side * (float) Math.sin(ang) * restRad[i] * dp;
            if (kind.jointed) {
                l.c = 12 * dp;
                l.a = (segA[i] - 5) * dp;
                l.b = (segB[i] - 3) * dp;
            } else {
                l.c = 0;
                l.a = segA[i] * dp;
                l.b = segB[i] * dp;
            }
        }
        femur.setStrokeWidth(4.4f * dp);
        tibia.setStrokeWidth(3.4f * dp);
        figStroke.setStrokeWidth(3.8f * dp);
        shadowStroke.setStrokeWidth(3.8f * dp);
        footStroke.setStrokeWidth(Math.max(1f, 1.7f * dp));
        hud.setStrokeWidth(Math.max(1f, w.density));
        silk.setStrokeWidth(Math.max(1f, 0.9f * w.density));
        labelText.setTextSize(11.5f * w.density);
        if (noiseShader != null) applyNoiseMatrix();
    }

    void place(float px, float py, float h) {
        x = px;
        y = py;
        heading = h;
        targetX = x;
        targetY = y;
        for (Leg l : legs) {
            toWorld(l.restAlong, l.restSide, p1);
            l.footX = p1[0];
            l.footY = p1[1];
        }
        for (Leg l : legs) solve(l);
    }

    private float margin() {
        return 36 * dp;
    }

    private float reach(Leg l) {
        return l.a + l.b + l.c * 0.6f;
    }

    // ------------------------------------------------------------ Takt
    void update(float dt) {
        time += dt;
        startle -= dt;
        hopCooldown -= dt;
        rappelCooldown -= dt;
        notifyTimer -= dt;
        favTimer -= dt;
        if (kind.adaptive) updateColor(dt);
        if (kind.glitch) updateGlitch(dt);
        if (kind.v2) {
            boolean ime = w.ime != null;
            if (ime && !hadIme && state == REST && rnd.nextFloat() < 0.6f) stateTimer = Math.min(stateTimer, 0.2f);
            hadIme = ime;
            if (keyHop) {
                keyHopTimer -= dt;
                if (keyHopTimer <= 0 || !ime) keyHop = false;
            }
        }
        if (state == SLEEP) {
            sleep(dt);
        } else if (state == RAPPEL) {
            rappel(dt);
        } else {
            think(dt);
            if (state == REST || state == TRAVEL) {
                move(dt);
                legs(dt);
            }
        }
        for (Leg l : legs) solve(l);
    }

    /** Braucht flüssige Bilder (sonst reicht der sparsame Ruhetakt). */
    boolean isBusy() {
        if (state == TRAVEL || state == RAPPEL) return true;
        if (Math.abs(vx) + Math.abs(vy) > 3 * dp) return true;
        for (Leg l : legs) if (l.stepping) return true;
        if (danceTimer > 0 || glitching()) return true;
        if (state == SLEEP && curl < 1) return true;
        return kind.adaptive && Math.abs(lightMix - (wantLight ? 1 : 0)) > 0.01f;
    }

    /** Langsame Animationen im Ruhetakt (Zzz, Ping-Blase). */
    boolean wantsIdleRedraw() {
        return state == SLEEP || notifyTimer > 0;
    }

    // ------------------------------------------------------------ Gehirn
    private void think(float dt) {
        stateTimer -= dt;
        if (state == REST) {
            if (kind.v2 && !goingToNotify && notifyTimer <= 0 && danceTimer <= 0 && !keyHop
                    && w.idleSeconds() > w.sleepThreshold()) {
                enterSleep();
                return;
            }
            if (danceTimer > 0) {
                danceTimer -= dt;
                heading = danceBase + 0.32f * (float) Math.sin(time * 20);
                if (danceTimer <= 0) heading = danceBase;
            } else {
                twitchTimer -= dt;
                if (twitchTimer <= 0) {
                    twitchTimer = 0.7f + rnd.nextFloat() * 1.8f;
                    if (rnd.nextFloat() < 0.45f) heading += (rnd.nextFloat() - 0.5f) * 0.6f;
                }
            }
            if (stateTimer <= 0) startTravel();
        } else {
            if (startle > 0 || goingToNotify || keyHop) {
                burstMoving = true;
            } else {
                burstTimer -= dt;
                if (burstTimer <= 0) {
                    burstMoving = !burstMoving || rnd.nextFloat() < 0.35f;
                    burstTimer = burstMoving ? 0.35f + rnd.nextFloat() * 1.1f
                            : 0.08f + rnd.nextFloat() * 0.35f;
                }
            }
            float d = dist(x, y, targetX, targetY);
            if (d < 10 * dp || stateTimer <= 0) arrive();
        }
    }

    private void startTravel() {
        pickTarget();
        state = TRAVEL;
        burstMoving = true;
        burstTimer = 0.5f + rnd.nextFloat();
        if (kind.v2 && !keyHop && rnd.nextFloat() < 0.55f) {
            spinneret(p1);
            dragging = true;
            dragX = p1[0];
            dragY = p1[1];
        }
    }

    private void arrive() {
        state = REST;
        float rest = (0.6f + rnd.nextFloat() * 3.2f) / (float) Math.sqrt(w.speed);
        if (rnd.nextFloat() < 0.15f) rest += 3f;
        finishDragline();
        if (goingToNotify) {
            goingToNotify = false;
            notifyTimer = 3.5f;
            rest = 3.8f;
        } else if (keyHop) {
            rest = 0.1f + rnd.nextFloat() * 0.5f;
        } else if (kind.v2 && targetAnchor != null && targetAnchor.fav) {
            danceTimer = 1.4f;
            danceBase = heading;
            favWord = targetAnchor.text;
            rest = 4f + rnd.nextFloat() * 3f;
            favTimer = rest;
            lastFavX = targetAnchor.r.centerX();
            lastFavY = targetAnchor.r.centerY();
            lastFavAt = SystemClock.uptimeMillis();
        } else if (kind.v2 && rest > 1.6f && rnd.nextFloat() < 0.4f) {
            rest = Math.max(rest, spinWeb() + 0.6f);
        }
        stateTimer = rest;
    }

    private void setTarget(Anchor a) {
        float m = margin();
        targetAnchor = a;
        targetX = clamp(a.r.centerX(), m, w.width - m);
        targetY = clamp(a.r.centerY(), m, w.height - m);
    }

    private void pickTarget() {
        int W = w.width, H = w.height;
        float m = margin() * 1.4f;
        List<Anchor> list = w.anchors;
        targetAnchor = null;
        stateTimer = 12f;

        if (kind.v2 && w.ime != null && (keyHop || rnd.nextFloat() < 0.85f)) {
            Anchor a = pickIn(list, w.ime, keyHop ? 25 * dp : 60 * dp, keyHop ? 200 * dp : 420 * dp);
            if (a != null) {
                setTarget(a);
                lastTrip = dist(x, y, targetX, targetY);
                return;
            }
        }
        if (kind.v2 && rnd.nextFloat() < 0.7f) {
            Anchor f = pickFav(list, m);
            if (f != null) {
                setTarget(f);
                lastTrip = dist(x, y, targetX, targetY);
                return;
            }
        }

        float minD = 90 * dp, maxD = rnd.nextFloat() < 0.2f ? 1e9f : 480 * dp;
        float fx = (float) Math.cos(heading), fy = (float) Math.sin(heading);
        Anchor best = null;
        float total = 0;
        for (Anchor a : list) {
            float cx = a.r.centerX(), cy = a.r.centerY();
            if (cx < m || cx > W - m || cy < m || cy > H - m) continue;
            float d = dist(x, y, cx, cy);
            if (d < minD || d > maxD) continue;
            float weight = Math.max(0.15f, 1f + 0.8f * ((cx - x) * fx + (cy - y) * fy) / d);
            if (crowded(cx, cy, 130 * dp)) weight *= 0.03f;
            total += weight;
            if (rnd.nextFloat() * total < weight) best = a;
        }
        if (best != null) {
            setTarget(best);
        } else {
            for (int tries = 0; tries < 12; tries++) {
                float ang = heading + (rnd.nextFloat() - 0.5f) * 3.2f;
                float d = 120 * dp + rnd.nextFloat() * 300 * dp;
                targetX = x + (float) Math.cos(ang) * d;
                targetY = y + (float) Math.sin(ang) * d;
                if (targetX > m && targetX < W - m && targetY > m && targetY < H - m) break;
            }
            targetX = clamp(targetX, m, W - m);
            targetY = clamp(targetY, m, H - m);
        }
        lastTrip = dist(x, y, targetX, targetY);
    }

    /** Ist dort schon (oder bald) eine andere Spinne? */
    private boolean crowded(float px, float py, float radius) {
        for (Spider o : w.spiders) {
            if (o == this) continue;
            if (dist(px, py, o.x, o.y) < radius) return true;
            if (o.state == TRAVEL && dist(px, py, o.targetX, o.targetY) < radius) return true;
        }
        return false;
    }

    private Anchor pickIn(List<Anchor> list, RectF area, float minD, float maxD) {
        Anchor inRange = null, any = null;
        int nRange = 0, nAny = 0;
        for (Anchor a : list) {
            float cx = a.r.centerX(), cy = a.r.centerY();
            if (!area.contains(cx, cy)) continue;
            nAny++;
            if (rnd.nextInt(nAny) == 0) any = a;
            float d = dist(x, y, cx, cy);
            if (d >= minD && d <= maxD) {
                nRange++;
                if (rnd.nextInt(nRange) == 0) inRange = a;
            }
        }
        return inRange != null ? inRange : any;
    }

    private Anchor pickFav(List<Anchor> list, float m) {
        boolean recent = SystemClock.uptimeMillis() - lastFavAt < 30000;
        Anchor pick = null;
        int n = 0;
        for (Anchor a : list) {
            if (!a.fav) continue;
            float cx = a.r.centerX(), cy = a.r.centerY();
            if (cx < m || cx > w.width - m || cy < m || cy > w.height - m) continue;
            if (dist(cx, cy, x, y) < 40 * dp) continue;
            if (recent && dist(cx, cy, lastFavX, lastFavY) < 30 * dp) continue;
            if (crowded(cx, cy, 120 * dp)) continue;
            n++;
            if (rnd.nextInt(n) == 0) pick = a;
        }
        return pick;
    }

    // ------------------------------------------------------------ Ereignisse
    void onTap(float tx, float ty) {
        if (state == RAPPEL) return;
        float d = dist(tx, ty, x, y);
        if (state == SLEEP) {
            if (d > 220 * dp) return;
            wake();
        }
        float m = margin();
        if (d < 170 * dp) {
            // erschrecken und weglaufen
            float dx = x - tx, dy = y - ty;
            float len = (float) Math.hypot(dx, dy);
            if (len < 1) {
                double a = rnd.nextDouble() * Math.PI * 2;
                dx = (float) Math.cos(a);
                dy = (float) Math.sin(a);
                len = 1;
            }
            float fd = (230 + rnd.nextFloat() * 120) * dp;
            targetX = clamp(x + dx / len * fd, m, w.width - m);
            targetY = clamp(y + dy / len * fd, m, w.height - m);
            targetAnchor = null;
            Anchor snap = nearestAnchor(targetX, targetY, 90 * dp);
            if (snap != null) setTarget(snap);
            startle = 1.4f;
            danceTimer = 0;
            beginTravelTo(5f);
            if (fx != null) glitchJump(0.5f);
        } else if (d < 600 * dp && rnd.nextFloat() < 0.45f) {
            // neugierig hinlaufen
            Anchor snap = nearestAnchor(tx, ty, 60 * dp);
            if (snap != null) setTarget(snap);
            else {
                targetAnchor = null;
                targetX = clamp(tx, m, w.width - m);
                targetY = clamp(ty, m, w.height - m);
            }
            beginTravelTo(8f);
        }
    }

    private void beginTravelTo(float timeout) {
        if (state != TRAVEL) finishDragline();
        state = TRAVEL;
        burstMoving = true;
        burstTimer = 0.6f;
        stateTimer = timeout;
        lastTrip = dist(x, y, targetX, targetY);
    }

    void onScroll() {
        if (!kind.v2 || state == SLEEP || state == RAPPEL || rappelCooldown > 0) return;
        if (rnd.nextFloat() < 0.5f) startRappel();
    }

    void onTyping() {
        if (!kind.v2 || state == SLEEP || state == RAPPEL || w.ime == null) return;
        keyHop = true;
        keyHopTimer = 3f;
        if (state == REST && hopCooldown <= 0) {
            stateTimer = Math.min(stateTimer, 0.05f);
            danceTimer = 0;
            hopCooldown = 0.35f;
        }
    }

    void onNotification() {
        if (!kind.v2 || state == RAPPEL) return;
        if (state == SLEEP) wake();
        float m = margin();
        if (w.status != null) {
            targetX = w.status.left + rnd.nextFloat() * w.status.width();
        } else {
            targetX = m + rnd.nextFloat() * (w.width - 2 * m);
        }
        targetX = clamp(targetX, m, w.width - m);
        targetY = m;
        targetAnchor = null;
        goingToNotify = true;
        danceTimer = 0;
        beginTravelTo(10f);
    }

    private Anchor nearestAnchor(float px, float py, float maxD) {
        Anchor best = null;
        float bd = maxD;
        for (Anchor a : w.anchors) {
            float d = dist(px, py, a.r.centerX(), a.r.centerY());
            if (d < bd) {
                bd = d;
                best = a;
            }
        }
        return best;
    }

    /** Nach einem neuen Scan: Füße, deren Wort verschwunden ist, rutschen ab. */
    void revalidateGrips(List<Anchor> list) {
        float tol = 4 * w.density;
        for (Leg l : legs) {
            if (l.grip == null) continue;
            Anchor hit = null;
            for (Anchor a : list) {
                if (l.footX >= a.r.left - tol && l.footX <= a.r.right + tol
                        && l.footY >= a.r.top - tol && l.footY <= a.r.bottom + tol) {
                    hit = a;
                    break;
                }
            }
            if (hit == null) l.lost = true; else l.grip = hit;
        }
    }

    // ------------------------------------------------------------ Bewegung
    private float boost() {
        if (startle > 0) return 2.4f;
        if (goingToNotify) return 1.5f;
        if (keyHop) return 1.3f;
        return 1f;
    }

    private void move(float dt) {
        float dvx = 0, dvy = 0;
        float boost = boost();
        if (state == TRAVEL) {
            float dx = targetX - x, dy = targetY - y;
            float d = (float) Math.hypot(dx, dy);
            float diff = wrap((float) Math.atan2(dy, dx) - heading);
            float maxSpeed = 175 * dp * w.speed * boost;
            float s = burstMoving ? maxSpeed * Math.min(1f, d / (70 * dp)) : 0;
            s *= clamp(1.4f - Math.abs(diff) / 1.6f, 0.15f, 1f);
            if (d > 0.001f) {
                dvx = dx / d * s;
                dvy = dy / d * s;
            }
            float turn = 3.6f * w.speed * (startle > 0 ? 2f : 1f) * dt;
            heading += clamp(diff, -turn, turn);
        }
        float stretch = 0;
        for (Leg l : legs) {
            if (l.stepping) continue;
            toWorld(l.hipAlong, l.hipSide, p1);
            stretch = Math.max(stretch, dist(p1[0], p1[1], l.footX, l.footY) / reach(l));
        }
        float brake = stretch > 1.05f ? 0.35f : 1f;
        // anderen Spinnen ausweichen
        float minGap = 95 * dp;
        for (Spider o : w.spiders) {
            if (o == this || o.state == RAPPEL) continue;
            float ox = x - o.x, oy = y - o.y;
            float od = (float) Math.hypot(ox, oy);
            if (od > 0.001f && od < minGap) {
                float push = (minGap - od) / minGap * 140 * dp * w.speed;
                dvx += ox / od * push;
                dvy += oy / od * push;
            }
        }
        float k = Math.min(1f, 9f * dt);
        vx += (dvx * brake - vx) * k;
        vy += (dvy * brake - vy) * k;
        x += vx * dt;
        y += vy * dt;
        x = clamp(x, margin(), w.width - margin());
        y = clamp(y, margin(), w.height - margin());
        heading = wrap(heading);
    }

    private void legs(float dt) {
        float stepDur = clamp(0.15f / (float) Math.sqrt(w.speed * boost()), 0.06f, 0.26f);
        float lead = stepDur * 1.2f + 0.04f;

        int active = 0;
        for (Leg l : legs) {
            if (!l.stepping) continue;
            l.t += dt / stepDur;
            if (l.t >= 1f) {
                l.t = 1f;
                l.stepping = false;
                l.footX = l.toX;
                l.footY = l.toY;
                l.grip = l.pendingGrip;
                l.lost = false;
            } else {
                float e = smooth(l.t);
                l.footX = l.fromX + (l.toX - l.fromX) * e;
                l.footY = l.fromY + (l.toY - l.fromY) * e;
                active++;
            }
            l.lift = l.stepping ? (float) Math.sin(Math.PI * l.t) : 0f;
        }

        for (int pass = 0; pass < 8 && active < 4; pass++) {
            Leg pick = null;
            float bestErr = 0;
            for (Leg l : legs) {
                if (l.stepping || neighbourStepping(l)) continue;
                toWorld(l.restAlong, l.restSide, p1);
                float err = dist(l.footX, l.footY, p1[0] + vx * lead, p1[1] + vy * lead);
                toWorld(l.hipAlong, l.hipSide, p2);
                float reach = reach(l);
                if (dist(p2[0], p2[1], l.footX, l.footY) > reach * 0.97f) err += reach;
                if (l.lost) err += reach;
                if (err > 0.30f * reach && err > bestErr) {
                    bestErr = err;
                    pick = l;
                }
            }
            if (pick == null) break;
            startStep(pick, lead);
            active++;
        }

        if (state == REST && active == 0) {
            regripTimer -= dt;
            if (regripTimer <= 0) {
                regripTimer = 0.18f + rnd.nextFloat() * 0.35f;
                Leg l = legs[rnd.nextInt(8)];
                if (l.grip == null && !neighbourStepping(l)) {
                    toWorld(l.restAlong, l.restSide, p1);
                    toWorld(l.hipAlong, l.hipSide, p2);
                    float[] out = new float[2];
                    Anchor g = findGrip(l, p1[0], p1[1], p2[0], p2[1], out);
                    if (g != null) beginStep(l, out[0], out[1], g);
                }
            }
        }
    }

    private boolean neighbourStepping(Leg l) {
        for (Leg o : legs) {
            if (o == l || !o.stepping) continue;
            if ((o.side == l.side && Math.abs(o.index - l.index) == 1)
                    || (o.side != l.side && o.index == l.index)) return true;
        }
        return false;
    }

    private void startStep(Leg l, float lead) {
        toWorld(l.restAlong, l.restSide, p1);
        float tx = p1[0] + vx * lead, ty = p1[1] + vy * lead;
        toWorld(l.hipAlong, l.hipSide, p2);
        float[] out = new float[2];
        Anchor g = findGrip(l, tx, ty, p2[0] + vx * lead, p2[1] + vy * lead, out);
        if (g != null) {
            tx = out[0];
            ty = out[1];
        } else {
            tx += (rnd.nextFloat() - 0.5f) * 8 * dp;
            ty += (rnd.nextFloat() - 0.5f) * 8 * dp;
        }
        beginStep(l, tx, ty, g);
    }

    private void beginStep(Leg l, float tx, float ty, Anchor g) {
        l.fromX = l.footX;
        l.fromY = l.footY;
        l.toX = tx;
        l.toY = ty;
        l.pendingGrip = g;
        l.grip = null;
        l.t = 0;
        l.stepping = true;
    }

    private Anchor findGrip(Leg self, float dx, float dy, float hx, float hy, float[] out) {
        float reach = reach(self);
        float grabRadius = 0.55f * reach;
        float small = 22 * dp;
        float crowd = 9 * dp;
        Anchor best = null;
        float bestScore = Float.MAX_VALUE;
        for (Anchor an : w.anchors) {
            RectF a = an.r;
            if (a.right < dx - grabRadius || a.left > dx + grabRadius
                    || a.bottom < dy - grabRadius || a.top > dy + grabRadius) continue;
            float cx, cy;
            if (a.width() < small && a.height() < small) {
                cx = a.centerX();
                cy = a.centerY();
            } else {
                float ix = Math.min(3 * w.density, a.width() / 2), iy = Math.min(3 * w.density, a.height() / 2);
                cx = clamp(dx, a.left + ix, a.right - ix);
                cy = clamp(dy, a.top + iy, a.bottom - iy);
            }
            float d = dist(cx, cy, dx, dy);
            if (d > grabRadius) continue;
            float hd = dist(cx, cy, hx, hy);
            if (hd > reach * 0.93f || hd < reach * 0.25f) continue;
            float score = d;
            for (Leg o : legs) {
                if (o == self) continue;
                float ox = o.stepping ? o.toX : o.footX, oy = o.stepping ? o.toY : o.footY;
                if (dist(ox, oy, cx, cy) < crowd) score += grabRadius * 0.7f;
            }
            if (score < bestScore) {
                bestScore = score;
                best = an;
                out[0] = cx;
                out[1] = cy;
            }
        }
        return best;
    }

    // ------------------------------------------------------------ V2: Fäden
    private void spinneret(float[] o) {
        toWorld(-REAR * dp, 0, o);
    }

    private void finishDragline() {
        if (!dragging) return;
        dragging = false;
        spinneret(p1);
        w.addSilk(dragX, dragY, p1[0], p1[1], 0, 0, 24f);
    }

    /** Kleines Netz zwischen Wörtern/Icons um sich herum. Gibt die Dauer zurück. */
    private float spinWeb() {
        float rmin = 45 * dp, rmax = 170 * dp;
        float[] px = new float[8], py = new float[8], pd = new float[8];
        boolean[] has = new boolean[8];
        for (Anchor an : w.anchors) {
            RectF a = an.r;
            float cx = clamp(x, a.left, a.right), cy = clamp(y, a.top, a.bottom);
            float d = dist(cx, cy, x, y);
            if (d < rmin || d > rmax) continue;
            double ang = Math.atan2(cy - y, cx - x);
            int s = (int) ((ang + Math.PI) / (Math.PI * 2) * 8) % 8;
            if (!has[s] || d < pd[s]) {
                has[s] = true;
                px[s] = cx;
                py[s] = cy;
                pd[s] = d;
            }
        }
        int count = 0;
        for (boolean b : has) if (b) count++;
        if (count < 3) return 0;
        float delay = 0, step = 0.22f, grow = 0.28f, life = 30f;
        for (int s = 0; s < 8; s++) {
            if (!has[s]) continue;
            w.addSilk(x, y, px[s], py[s], delay, grow, life);
            delay += step;
        }
        for (float frac : new float[]{0.5f, 0.8f}) {
            for (int s = 0; s < 8; s++) {
                int n = (s + 1) % 8;
                if (!has[s] || !has[n]) continue;
                w.addSilk(x + (px[s] - x) * frac, y + (py[s] - y) * frac,
                        x + (px[n] - x) * frac, y + (py[n] - y) * frac, delay, 0.2f, life);
                delay += 0.12f;
            }
        }
        return delay + 0.3f;
    }

    // ------------------------------------------------------------ V2: Abseilen
    private void startRappel() {
        spinneret(p1);
        float space = w.height - margin() - p1[1] - 30 * dp;
        float len = Math.min(space, (150 + rnd.nextFloat() * 170) * dp);
        if (len < 70 * dp) return;
        finishDragline();
        ropeX = p1[0];
        ropeY = p1[1];
        ropeMax = ropeLen = len;
        ext = 0;
        extV = 0;
        rappelT = 0;
        swingAmp = (rnd.nextBoolean() ? -1 : 1) * (12 + rnd.nextFloat() * 26) * dp;
        state = RAPPEL;
        vx = vy = 0;
        danceTimer = 0;
        rappelCooldown = 10f;
        for (Leg l : legs) {
            l.stepping = false;
            l.grip = null;
            l.pendingGrip = null;
        }
    }

    private void rappel(float dt) {
        rappelT += dt;
        float climbStart = 2.3f;
        if (rappelT > climbStart) ropeLen = Math.max(ropeMax * 0.5f, ropeLen - 110 * dp * dt);
        float acc = 2400 * dp;
        if (ext > ropeLen) acc -= 70f * (ext - ropeLen) + 7f * extV;
        extV += acc * dt;
        ext += extV * dt;
        if (ext < 0) {
            ext = 0;
            extV = 0;
        }
        float sx = swingAmp * (float) Math.sin(rappelT * 3.4f) * (float) Math.exp(-rappelT * 0.7f);
        float want = (float) (Math.PI / 2) + 0.15f * (float) Math.sin(rappelT * 2.1f);
        heading = wrap(heading + wrap(want - heading) * Math.min(1f, 8f * dt));
        float fx = (float) Math.cos(heading), fy = (float) Math.sin(heading);
        float rx = ropeX + sx, ry = ropeY + ext;
        x = rx + fx * REAR * dp;
        y = ry + fy * REAR * dp;
        // Beine zappeln angezogen in der Luft
        float k = 1f - (float) Math.exp(-16f * dt);
        for (Leg l : legs) {
            float along = l.restAlong * 0.5f + (float) Math.sin(time * 11 + l.index * 1.7f + l.side) * 5 * dp;
            float side = l.restSide * 0.55f + (float) Math.cos(time * 9 + l.index) * 4 * dp;
            toWorld(along, side, p1);
            l.footX += (p1[0] - l.footX) * k;
            l.footY += (p1[1] - l.footY) * k;
            l.lift = 0.6f;
        }
        float end = climbStart + (ropeMax * 0.5f) / (110 * dp) + 0.6f;
        if (rappelT > end) {
            spinneret(p1);
            w.addSilk(ropeX, ropeY, p1[0], p1[1], 0, 0, 18f);
            state = REST;
            stateTimer = 0.8f + rnd.nextFloat();
            for (Leg l : legs) {
                l.lift = 0;
                l.lost = true;
            }
        }
    }

    // ------------------------------------------------------------ V2: Schlafen
    private void enterSleep() {
        finishDragline();
        state = SLEEP;
        curl = 0;
        vx = vy = 0;
        sleptAt = w.lastUserActivity;
        for (Leg l : legs) {
            l.stepping = false;
            l.grip = null;
            l.pendingGrip = null;
            l.fromX = l.footX;
            l.fromY = l.footY;
            l.lift = 0;
        }
    }

    private void sleep(float dt) {
        curl = Math.min(1f, curl + dt / 1.1f);
        float e = smooth(curl);
        for (Leg l : legs) {
            toWorld(l.restAlong * 0.45f, l.restSide * 0.5f, p1);
            l.footX = l.fromX + (p1[0] - l.fromX) * e;
            l.footY = l.fromY + (p1[1] - l.fromY) * e;
        }
        if (w.lastUserActivity != sleptAt) wake();
    }

    private void wake() {
        if (state != SLEEP) return;
        state = REST;
        stateTimer = 0.8f + rnd.nextFloat() * 0.8f;
        heading += (rnd.nextFloat() - 0.5f) * 0.5f;
        for (Leg l : legs) l.lost = true;
    }

    // ------------------------------------------------------------ V3 / V4
    private void updateColor(float dt) {
        lumTimer -= dt;
        if (lumTimer <= 0) {
            lumTimer = 0.4f;
            float lum = w.lumAround(x, y, 120 * dp);
            if (lum >= 0) {
                if (lum < 0.36f) wantLight = true;
                else if (lum > 0.56f) wantLight = false;
            } else {
                wantLight = w.systemDark;
            }
        }
        float t = wantLight ? 1 : 0;
        lightMix += clamp(t - lightMix, -dt * 2.5f, dt * 2.5f);
    }

    /** Für die Vorschau: Farbe direkt setzen (0 = schwarz, 1 = weiß). */
    void setLightMix(float m) {
        lightMix = m;
        wantLight = m > 0.5f;
    }

    boolean glitching() {
        return fx != null && fx.active();
    }

    private void updateGlitch(float dt) {
        if (fx.update(dt, state == SLEEP)) rebuildNoise();
        // ab und zu ein Glitch-Sprung nach vorne (teleportiert ein Stück)
        if (state == TRAVEL) {
            glitchHopTimer -= dt;
            if (glitchHopTimer <= 0) {
                glitchHopTimer = 2.5f + rnd.nextFloat() * 4f;
                if (dist(x, y, targetX, targetY) > 130 * dp && rnd.nextFloat() < 0.6f) glitchJump(0.45f);
            }
        }
    }

    /** Teleportiert einen Teil der Strecke zum Ziel, mit großem Glitch. */
    private void glitchJump(float frac) {
        float dx = (targetX - x) * frac, dy = (targetY - y) * frac;
        float len = (float) Math.hypot(dx, dy), max = 110 * dp;
        if (len > max) {
            dx *= max / len;
            dy *= max / len;
        }
        float nx = clamp(x + dx, margin(), w.width - margin()), ny = clamp(y + dy, margin(), w.height - margin());
        dx = nx - x;
        dy = ny - y;
        x = nx;
        y = ny;
        for (Leg l : legs) {
            l.footX += dx;
            l.footY += dy;
            l.fromX += dx;
            l.fromY += dy;
            l.toX += dx;
            l.toY += dy;
            l.grip = null;
            l.pendingGrip = null;
            l.lost = true;
        }
        rebuildNoise();
        fx.trigger(true);
    }

    private void rebuildNoise() {
        int n = 10;
        if (noise == null) noise = Bitmap.createBitmap(n, n, Bitmap.Config.ARGB_8888);
        for (int i = 0; i < n; i++) {
            for (int j = 0; j < n; j++) {
                float v = grnd.nextFloat();
                int c = v < 0.55f ? INK : v < 0.8f ? 0xFF2B2B2B : v < 0.93f ? 0xFF4A4A4A
                        : v < 0.985f ? 0xFFE8E8E8 : PINK;
                noise.setPixel(i, j, c);
            }
        }
        noiseShader = new BitmapShader(noise, Shader.TileMode.REPEAT, Shader.TileMode.REPEAT);
        applyNoiseMatrix();
    }

    private void applyNoiseMatrix() {
        Matrix m = new Matrix();
        float px = Math.max(1f, 2.2f * dp);
        m.setScale(px, px);
        noiseShader.setLocalMatrix(m);
    }

    // ------------------------------------------------------------ IK
    private void solve(Leg l) {
        toWorld(l.hipAlong, l.hipSide, p1);
        l.hipX = p1[0];
        l.hipY = p1[1];
        float sx = l.hipX, sy = l.hipY;
        if (l.c > 0) {
            // Hüftglied zeigt halb nach außen, halb zum Fuß
            float ox = l.hipX - x, oy = l.hipY - y;
            float ol = (float) Math.hypot(ox, oy);
            float fx = l.footX - l.hipX, fy = l.footY - l.hipY;
            float fl = (float) Math.hypot(fx, fy);
            float dx = (ol > 0 ? ox / ol : 0) + (fl > 0 ? fx / fl : 0);
            float dy = (ol > 0 ? oy / ol : 0) + (fl > 0 ? fy / fl : 0);
            float dl = (float) Math.hypot(dx, dy);
            if (dl > 0.001f) {
                l.coxX = l.hipX + dx / dl * l.c;
                l.coxY = l.hipY + dy / dl * l.c;
            } else {
                l.coxX = l.hipX;
                l.coxY = l.hipY;
            }
            sx = l.coxX;
            sy = l.coxY;
        }
        float dx = l.footX - sx, dy = l.footY - sy;
        float d = (float) Math.hypot(dx, dy);
        if (d < 0.001f) {
            l.kneeX = sx;
            l.kneeY = sy;
            return;
        }
        float a = l.a, b = l.b;
        float dc = clamp(d, Math.abs(a - b) + 0.01f, a + b - 0.01f);
        float cosA = (a * a + dc * dc - b * b) / (2 * a * dc);
        float sinA = (float) Math.sqrt(Math.max(0, 1 - cosA * cosA));
        float ux = dx / d, uy = dy / d;
        float nx = -uy, ny = ux;
        float k1x = sx + (ux * cosA + nx * sinA) * a, k1y = sy + (uy * cosA + ny * sinA) * a;
        float k2x = sx + (ux * cosA - nx * sinA) * a, k2y = sy + (uy * cosA - ny * sinA) * a;
        float d1 = dist(k1x, k1y, x, y), d2 = dist(k2x, k2y, x, y);
        if (l.bend > 0 && d2 > d1 + 2 * dp) l.bend = -1;
        else if (l.bend < 0 && d1 > d2 + 2 * dp) l.bend = 1;
        l.kneeX = l.bend > 0 ? k1x : k2x;
        l.kneeY = l.bend > 0 ? k1y : k2y;
        if (l.lift > 0) {
            float ox = l.kneeX - x, oy = l.kneeY - y;
            float od = (float) Math.hypot(ox, oy);
            if (od > 0.001f) {
                l.kneeX += ox / od * l.lift * 5 * dp;
                l.kneeY += oy / od * l.lift * 5 * dp;
            }
        }
    }

    // ------------------------------------------------------------ Zeichnen
    void draw(Canvas c) {
        int ink = kind.adaptive ? lerpColor(INK, LIGHT, lightMix) : INK;

        if (w.hud && state != SLEEP && state != RAPPEL) drawHud(c);
        if (dragging) {
            spinneret(p1);
            c.drawLine(dragX, dragY, p1[0], p1[1], silk);
        }
        if (state == RAPPEL) {
            spinneret(p1);
            c.drawLine(ropeX, ropeY, p1[0], p1[1], silk);
        }

        drawShadow(c, state == RAPPEL ? 3.2f : 1f);

        if (glitching()) {
            fx.draw(c, fc -> drawMain(fc, ink), x, y, 140 * dp, dp);
        } else {
            if (kind.glitch) {
                // ruhiger Zustand: leichter Druckversatz
                drawFigure(c, 0x9900E5FF, -1.6f * dp, 0);
                drawFigure(c, 0x99FF2D95, 1.6f * dp, 0);
            }
            drawMain(c, ink);
        }

        if (state == SLEEP) drawZzz(c);
        if (notifyTimer > 0) drawPing(c);
        if (w.showLabel) drawLabel(c);
    }

    private void drawShadow(Canvas c, float hover) {
        float base = kind.adaptive ? 0x2E + (0x12 - 0x2E) * lightMix : 0x2E;
        int col = ((int) base) << 24;
        shadow.setColor(col);
        shadowStroke.setColor(col);
        float sx = 1.6f * dp * hover, sy = 2.6f * dp * hover;
        for (Leg l : legs) {
            float lx = sx * (1 + l.lift * 2.5f), ly = sy * (1 + l.lift * 2.5f);
            float ax = l.c > 0 ? l.coxX : l.hipX, ay = l.c > 0 ? l.coxY : l.hipY;
            c.drawLine(ax + sx, ay + sy, l.kneeX + sx * 1.6f, l.kneeY + sy * 1.6f, shadowStroke);
            c.drawLine(l.kneeX + sx * 1.6f, l.kneeY + sy * 1.6f, l.footX + lx, l.footY + ly, shadowStroke);
        }
        c.save();
        c.translate(x + sx * 1.3f, y + sy * 1.3f);
        c.rotate((float) Math.toDegrees(heading));
        drawBody(c, shadow);
        c.restore();
    }

    /** Nur Umriss (für den Farbversatz beim Glitch). */
    private void drawFigure(Canvas c, int color, float ox, float oy) {
        figStroke.setColor(color);
        figFill.setColor(color);
        c.save();
        c.translate(ox, oy);
        for (Leg l : legs) {
            if (l.c > 0) c.drawLine(l.hipX, l.hipY, l.coxX, l.coxY, figStroke);
            float ax = l.c > 0 ? l.coxX : l.hipX, ay = l.c > 0 ? l.coxY : l.hipY;
            c.drawLine(ax, ay, l.kneeX, l.kneeY, figStroke);
            c.drawLine(l.kneeX, l.kneeY, l.footX, l.footY, figStroke);
        }
        c.translate(x, y);
        c.rotate((float) Math.toDegrees(heading));
        drawBody(c, figFill);
        c.restore();
    }

    private void drawMain(Canvas c, int ink) {
        femur.setColor(ink);
        tibia.setColor(ink);
        fill.setColor(ink);
        fill.setShader(kind.glitch ? noiseShader : null);
        footStroke.setColor(ink);
        footFill.setColor(kind.adaptive ? lerpColor(Color.WHITE, INK, lightMix) : Color.WHITE);

        for (Leg l : legs) {
            if (l.c > 0) c.drawLine(l.hipX, l.hipY, l.coxX, l.coxY, femur);
            float ax = l.c > 0 ? l.coxX : l.hipX, ay = l.c > 0 ? l.coxY : l.hipY;
            c.drawLine(ax, ay, l.kneeX, l.kneeY, femur);
            c.drawLine(l.kneeX, l.kneeY, l.footX, l.footY, tibia);
        }
        c.save();
        c.translate(x, y);
        c.rotate((float) Math.toDegrees(heading));
        if (state == SLEEP) {
            float s = 1f + 0.04f * (float) Math.sin(time * 2.2f);
            c.scale(s, s);
        }
        drawBody(c, fill);
        fill.setShader(null);
        c.drawCircle(-6 * dp, 3 * dp, 2.8f * dp, joint);
        c.restore();

        float jr = 3.1f * dp;
        for (Leg l : legs) {
            drawJoint(c, l.hipX, l.hipY, jr);
            if (l.c > 0) drawJoint(c, l.coxX, l.coxY, jr * 0.9f);
            drawJoint(c, l.kneeX, l.kneeY, jr);
            float half = 3.6f * dp * (1 + 0.45f * l.lift);
            r.set(l.footX - half, l.footY - half, l.footX + half, l.footY + half);
            c.drawRect(r, footFill);
            c.drawRect(r, footStroke);
        }
    }

    private void drawJoint(Canvas c, float jx, float jy, float rad) {
        if (kind.glitch) c.drawRect(jx - rad, jy - rad, jx + rad, jy + rad, joint);
        else c.drawCircle(jx, jy, rad, joint);
    }

    private void drawBody(Canvas c, Paint p) {
        float rad = kind.glitch ? 0 : 2.5f * dp;
        r.set(-12 * dp, -12 * dp, 14 * dp, 12 * dp);
        c.drawRoundRect(r, rad, rad, p);
        r.set(13 * dp, -7 * dp, 19 * dp, 7 * dp);
        c.drawRoundRect(r, rad, rad, p);
        r.set(-REAR * dp, -5 * dp, -11 * dp, 5 * dp);
        c.drawRoundRect(r, rad, rad, p);
    }

    private void drawHud(Canvas c) {
        Anchor last = null;
        float pad = 1.5f * w.density;
        for (Leg l : legs) {
            Anchor g = l.stepping ? l.pendingGrip : l.grip;
            if (g == null || g == last) continue;
            last = g;
            hud.setColor(g.fav && kind.v2 ? PINK : BLUE);
            hud.setAlpha(l.stepping ? (int) (70 * l.t) : 110);
            c.drawRect(g.r.left - pad, g.r.top - pad, g.r.right + pad, g.r.bottom + pad, hud);
        }
    }

    private void drawZzz(Canvas c) {
        int old = labelText.getColor();
        float oldSize = labelText.getTextSize();
        labelText.setColor(BLUE);
        for (int k = 0; k < 3; k++) {
            float ph = (time * 0.45f + k / 3f) % 1f;
            float zx = x + (10 + ph * 22) * dp + (float) Math.sin(ph * 6) * 3 * dp;
            float zy = y - (16 + ph * 42) * dp;
            labelText.setTextSize((10 + ph * 8) * w.density);
            labelText.setAlpha((int) (255 * Math.sin(ph * Math.PI)));
            c.drawText(k % 2 == 0 ? "z" : "Z", zx, zy, labelText);
        }
        labelText.setAlpha(255);
        labelText.setColor(old);
        labelText.setTextSize(oldSize);
    }

    private void drawPing(Canvas c) {
        if (((int) (time * 4)) % 2 == 1) return; // blinkt
        float s = 8 * w.density;
        float bx = x + 16 * dp, by = y - 30 * dp;
        c.drawRect(bx - s, by - s, bx + s, by + s, labelBg);
        float old = labelText.getTextSize();
        labelText.setTextSize(13 * w.density);
        float tw = labelText.measureText("!");
        c.drawText("!", bx - tw / 2, by + 4.5f * w.density, labelText);
        labelText.setTextSize(old);
    }

    private void drawLabel(Canvas c) {
        String l1 = kind.label;
        String l2;
        if (state == SLEEP) l2 = "zzz";
        else if (state == RAPPEL) l2 = "↓ " + Math.round(ext) + " px";
        else if (notifyTimer > 0) l2 = "PING!";
        else if (favTimer > 0 && favWord != null) l2 = "♥ " + favWord.toUpperCase(Locale.ROOT);
        else if (keyHop) l2 = "tap tap";
        else l2 = Math.round(state == TRAVEL ? dist(x, y, targetX, targetY) : lastTrip) + " px";
        Random gr = glitching() ? fx.stepRandom(7) : null;
        if (gr != null) {
            l1 = scramble(l1, gr);
            l2 = scramble(l2, gr);
        }
        float pad = 4 * w.density;
        float lh = labelText.getTextSize() * 1.15f;
        float tw = Math.max(labelText.measureText(l1), labelText.measureText(l2)) + pad * 2;
        float h = lh * 2 + pad * 1.4f;
        float lx = x + 30 * dp, ly = y - 12 * dp - h / 2;
        if (lx + tw > w.width - 4 * w.density) lx = x - 30 * dp - tw;
        ly = clamp(ly, 4 * w.density, w.height - h - 4 * w.density);
        if (gr != null) {
            // Schild zuckt, flackert in Glitch-Farben und hat einen Farbschatten
            lx += (gr.nextFloat() - 0.5f) * 14 * dp;
            int[] bgs = {BLUE, BLUE, 0xFFFF2D95, 0xFF00B8D4, 0xFF0E0E0E};
            float sh = (2 + gr.nextFloat() * 4) * dp;
            labelBg.setColor(gr.nextBoolean() ? 0xFF00E5FF : 0xFFFF2D95);
            c.drawRect(lx + sh, ly - sh * 0.4f, lx + tw + sh, ly + h - sh * 0.4f, labelBg);
            labelBg.setColor(bgs[gr.nextInt(bgs.length)]);
        }
        c.drawRect(lx, ly, lx + tw, ly + h, labelBg);
        labelBg.setColor(BLUE);
        c.drawText(l1, lx + pad, ly + pad * 0.6f + lh * 0.85f, labelText);
        c.drawText(l2, lx + pad, ly + pad * 0.6f + lh * 1.85f, labelText);
    }

    private static String scramble(String s, Random grnd) {
        String glyphs = "#@%&$/\\_01<>";
        char[] ch = s.toCharArray();
        for (int i = 0; i < ch.length; i++) {
            if (ch[i] != ' ' && grnd.nextFloat() < 0.25f) ch[i] = glyphs.charAt(grnd.nextInt(glyphs.length()));
        }
        return new String(ch);
    }

    // ------------------------------------------------------------ Mathe
    private void toWorld(float along, float side, float[] o) {
        float fx = (float) Math.cos(heading), fy = (float) Math.sin(heading);
        o[0] = x + fx * along - fy * side;
        o[1] = y + fy * along + fx * side;
    }

    static float dist(float ax, float ay, float bx, float by) {
        return (float) Math.hypot(ax - bx, ay - by);
    }

    static float clamp(float v, float lo, float hi) {
        if (hi < lo) return (lo + hi) / 2;
        return v < lo ? lo : (v > hi ? hi : v);
    }

    private static float smooth(float t) {
        return t * t * (3 - 2 * t);
    }

    private static float wrap(float a) {
        while (a > Math.PI) a -= (float) (2 * Math.PI);
        while (a < -Math.PI) a += (float) (2 * Math.PI);
        return a;
    }

    private static int lerpColor(int a, int b, float t) {
        int ar = (a >> 16) & 0xFF, ag = (a >> 8) & 0xFF, ab = a & 0xFF, aa = (a >>> 24);
        int br = (b >> 16) & 0xFF, bg = (b >> 8) & 0xFF, bb = b & 0xFF, ba = (b >>> 24);
        return ((int) (aa + (ba - aa) * t) << 24) | ((int) (ar + (br - ar) * t) << 16)
                | ((int) (ag + (bg - ag) * t) << 8) | (int) (ab + (bb - ab) * t);
    }
}
