package dev.crawler.pet;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.RectF;
import android.graphics.Typeface;
import android.view.Choreographer;
import android.view.View;

import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.Random;

/**
 * Zeichnet und simuliert CRAWLER/02: ein schwarzer Körper mit acht Beinen, deren Füße sich per
 * inverser Kinematik an Wörtern, App-Icons und Buttons festhalten.
 */
final class CrawlerView extends View implements Choreographer.FrameCallback {

    // ---------------------------------------------------------------- Bein
    private static final class Leg {
        int side;            // -1 links, +1 rechts
        int index;           // 0 = vorne … 3 = hinten
        float hipAlong, hipSide, restAlong, restSide, a, b; // Körperkoordinaten (px)
        float footX, footY;  // Welt
        float fromX, fromY, toX, toY;
        boolean stepping;
        float t;
        RectF grip;          // festgehaltenes Wort/Icon (oder null)
        RectF pendingGrip;
        boolean lost;
        int bend = 1;
        // berechnet pro Frame
        float hipX, hipY, kneeX, kneeY, lift;
    }

    private static final int PINK = 0xFFFF4F7B;
    private static final int INK = 0xFF0E0E0E;
    private static final int BLUE = 0xFF1F45FF;

    private final float density;
    private float dp; // density * Größe
    private float scalePct = Prefs.DEFAULT_SCALE / 100f;
    private float speed = Prefs.DEFAULT_SPEED / 100f;
    private boolean showLabel = true, showHud = true;

    private final Leg[] legs = new Leg[8];
    private final Random rnd = new Random();

    // Körperzustand
    private float x, y, vx, vy, heading;
    private boolean placed;

    // Gehirn
    private static final int REST = 0, TRAVEL = 1;
    private int state = REST;
    private float stateTimer = 1f, burstTimer, regripTimer, twitchTimer = 1f;
    private boolean burstMoving = true;
    private float targetX, targetY, lastTrip;

    private List<RectF> anchors = Collections.emptyList();
    private final int[] loc = new int[2];

    private final Paint femur = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint tibia = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint fill = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint joint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint footFill = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint footStroke = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint hud = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint labelBg = new Paint();
    private final Paint labelText = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint shadow = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint shadowStroke = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final RectF r = new RectF();

    private boolean running;
    private long lastFrameNs;

    CrawlerView(Context c) {
        super(c);
        density = c.getResources().getDisplayMetrics().density;
        setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
        for (int i = 0; i < 8; i++) {
            Leg l = new Leg();
            l.side = i < 4 ? -1 : 1;
            l.index = i % 4;
            l.bend = l.side;
            legs[i] = l;
        }
        femur.setStyle(Paint.Style.STROKE);
        femur.setStrokeCap(Paint.Cap.ROUND);
        femur.setColor(INK);
        tibia.setStyle(Paint.Style.STROKE);
        tibia.setStrokeCap(Paint.Cap.ROUND);
        tibia.setColor(INK);
        fill.setColor(INK);
        joint.setColor(PINK);
        footFill.setColor(Color.WHITE);
        footStroke.setStyle(Paint.Style.STROKE);
        footStroke.setColor(INK);
        hud.setStyle(Paint.Style.STROKE);
        hud.setColor(BLUE);
        labelBg.setColor(BLUE);
        labelText.setColor(Color.WHITE);
        labelText.setTypeface(Typeface.create(Typeface.MONOSPACE, Typeface.BOLD));
        shadow.setColor(0x2E000000);
        shadowStroke.setColor(0x2E000000);
        shadowStroke.setStyle(Paint.Style.STROKE);
        shadowStroke.setStrokeCap(Paint.Cap.ROUND);
        applyGeometry();
    }

    // ------------------------------------------------------------ Einstellungen
    void setLook(int scalePercent, int speedPercent, boolean label, boolean hudOn) {
        scalePct = Math.max(0.3f, scalePercent / 100f);
        speed = Math.max(0.3f, speedPercent / 100f);
        showLabel = label;
        showHud = hudOn;
        applyGeometry();
        invalidate();
    }

    private void applyGeometry() {
        dp = density * scalePct;
        // Werte in dp bei 100 %: Hüfte entlang Körper, Ruhewinkel, Ruheradius, Segmentlängen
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
            l.a = segA[i] * dp;
            l.b = segB[i] * dp;
        }
        femur.setStrokeWidth(4.4f * dp);
        tibia.setStrokeWidth(3.4f * dp);
        shadowStroke.setStrokeWidth(3.8f * dp);
        footStroke.setStrokeWidth(Math.max(1f, 1.7f * dp));
        hud.setStrokeWidth(Math.max(1f, density));
        labelText.setTextSize(11.5f * density);
    }

    void setAnchors(List<RectF> screenRects) {
        getLocationOnScreen(loc);
        ArrayList<RectF> list = new ArrayList<>(screenRects.size());
        for (RectF s : screenRects) {
            RectF v = new RectF(s);
            v.offset(-loc[0], -loc[1]);
            list.add(v);
        }
        anchors = list;
        // Füße, deren Wort verschwunden ist (z.B. gescrollt), rutschen ab
        float tol = 4 * density;
        for (Leg l : legs) {
            if (l.grip == null) continue;
            RectF hit = null;
            for (RectF a : list) {
                if (l.footX >= a.left - tol && l.footX <= a.right + tol
                        && l.footY >= a.top - tol && l.footY <= a.bottom + tol) {
                    hit = a;
                    break;
                }
            }
            if (hit == null) l.lost = true; else l.grip = hit;
        }
    }

    // ------------------------------------------------------------ Lebenszyklus
    void start() {
        if (running) return;
        running = true;
        lastFrameNs = 0;
        Choreographer.getInstance().postFrameCallback(this);
    }

    void stop() {
        running = false;
        Choreographer.getInstance().removeFrameCallback(this);
    }

    @Override
    protected void onSizeChanged(int w, int h, int ow, int oh) {
        super.onSizeChanged(w, h, ow, oh);
        if (!placed && w > 0 && h > 0) {
            x = w * 0.5f;
            y = h * 0.55f;
            heading = (float) (-Math.PI / 2);
            for (Leg l : legs) {
                float[] p = toWorld(l.restAlong, l.restSide);
                l.footX = p[0];
                l.footY = p[1];
            }
            placed = true;
            targetX = x;
            targetY = y;
        } else {
            x = clamp(x, margin(), w - margin());
            y = clamp(y, margin(), h - margin());
            state = REST;
            stateTimer = 0.3f;
        }
    }

    @Override
    public void doFrame(long now) {
        if (!running) return;
        float dt = lastFrameNs == 0 ? 1f / 60 : (now - lastFrameNs) / 1e9f;
        lastFrameNs = now;
        dt = Math.min(dt, 1f / 20);
        if (placed && getWidth() > 0) {
            update(dt);
            invalidate();
        }
        Choreographer.getInstance().postFrameCallback(this);
    }

    // ------------------------------------------------------------ Simulation
    private float margin() {
        return 36 * dp;
    }

    void update(float dt) {
        think(dt);
        move(dt);
        legs(dt);
    }

    private void think(float dt) {
        stateTimer -= dt;
        if (state == REST) {
            // gelegentliches Zucken
            twitchTimer -= dt;
            if (twitchTimer <= 0) {
                twitchTimer = 0.7f + rnd.nextFloat() * 1.8f;
                if (rnd.nextFloat() < 0.45f) heading += (rnd.nextFloat() - 0.5f) * 0.6f;
            }
            if (stateTimer <= 0) {
                pickTarget();
                state = TRAVEL;
                burstMoving = true;
                burstTimer = 0.5f + rnd.nextFloat();
            }
        } else {
            burstTimer -= dt;
            if (burstTimer <= 0) {
                burstMoving = !burstMoving || rnd.nextFloat() < 0.35f;
                burstTimer = burstMoving ? 0.35f + rnd.nextFloat() * 1.1f
                        : 0.08f + rnd.nextFloat() * 0.35f;
            }
            float d = dist(x, y, targetX, targetY);
            if (d < 10 * dp || stateTimer <= 0) {
                state = REST;
                stateTimer = (0.6f + rnd.nextFloat() * 3.2f) / (float) Math.sqrt(speed);
                if (rnd.nextFloat() < 0.15f) stateTimer += 3f; // ab und zu längere Pause
            }
        }
    }

    private void pickTarget() {
        int w = getWidth(), h = getHeight();
        float m = margin() * 1.4f;
        float minD = 90 * dp, maxD = rnd.nextFloat() < 0.2f ? 1e9f : 480 * dp;
        float fx = (float) Math.cos(heading), fy = (float) Math.sin(heading);

        List<RectF> list = anchors;
        RectF best = null;
        float total = 0;
        // gewichtete Zufallsauswahl (Reservoir) – lieber nach vorne als zurück
        for (RectF a : list) {
            float cx = a.centerX(), cy = a.centerY();
            if (cx < m || cx > w - m || cy < m || cy > h - m) continue;
            float d = dist(x, y, cx, cy);
            if (d < minD || d > maxD) continue;
            float dirDot = ((cx - x) * fx + (cy - y) * fy) / d;
            float weight = 1f + 0.8f * dirDot;
            weight = Math.max(0.15f, weight);
            total += weight;
            if (rnd.nextFloat() * total < weight) best = a;
        }
        if (best != null) {
            targetX = best.centerX();
            targetY = best.centerY();
        } else {
            // nichts zum Festhalten in Reichweite: frei herumlaufen
            for (int tries = 0; tries < 12; tries++) {
                float ang = heading + (rnd.nextFloat() - 0.5f) * 3.2f;
                float d = 120 * dp + rnd.nextFloat() * 300 * dp;
                targetX = x + (float) Math.cos(ang) * d;
                targetY = y + (float) Math.sin(ang) * d;
                if (targetX > m && targetX < w - m && targetY > m && targetY < h - m) break;
            }
            targetX = clamp(targetX, m, w - m);
            targetY = clamp(targetY, m, h - m);
        }
        lastTrip = dist(x, y, targetX, targetY);
        stateTimer = 12f; // Sicherheits-Timeout
    }

    private void move(float dt) {
        float dvx = 0, dvy = 0;
        if (state == TRAVEL) {
            float dx = targetX - x, dy = targetY - y;
            float d = (float) Math.hypot(dx, dy);
            float desiredHeading = (float) Math.atan2(dy, dx);
            float diff = angleDiff(desiredHeading, heading);
            float maxSpeed = 175 * dp * speed;
            float s = burstMoving ? maxSpeed * Math.min(1f, d / (70 * dp)) : 0;
            // erst drehen, wenn das Ziel hinter ihr liegt
            s *= clamp(1.4f - Math.abs(diff) / 1.6f, 0.15f, 1f);
            if (d > 0.001f) {
                dvx = dx / d * s;
                dvy = dy / d * s;
            }
            float turn = 3.6f * speed * dt;
            heading += clamp(diff, -turn, turn);
        }
        // Beine überdehnt? Dann bremsen
        float stretch = 0;
        for (Leg l : legs) {
            if (l.stepping) continue;
            float[] hp = toWorld(l.hipAlong, l.hipSide);
            float over = dist(hp[0], hp[1], l.footX, l.footY) / (l.a + l.b);
            stretch = Math.max(stretch, over);
        }
        float brake = stretch > 1.05f ? 0.35f : 1f;
        float k = Math.min(1f, 9f * dt);
        vx += (dvx * brake - vx) * k;
        vy += (dvy * brake - vy) * k;
        x += vx * dt;
        y += vy * dt;
        x = clamp(x, margin(), getWidth() - margin());
        y = clamp(y, margin(), getHeight() - margin());
        heading = wrap(heading);
    }

    private void legs(float dt) {
        float stepDur = clamp(0.15f / (float) Math.sqrt(speed), 0.07f, 0.26f);
        float lead = stepDur * 1.2f + 0.04f;

        // Schritte fortsetzen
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

        // Kandidaten für neue Schritte bewerten
        float bestErr;
        for (int pass = 0; pass < 8 && active < 4; pass++) {
            Leg pick = null;
            bestErr = 0;
            for (Leg l : legs) {
                if (l.stepping || neighbourStepping(l)) continue;
                float[] rest = toWorld(l.restAlong, l.restSide);
                rest[0] += vx * lead;
                rest[1] += vy * lead;
                float err = dist(l.footX, l.footY, rest[0], rest[1]);
                float[] hp = toWorld(l.hipAlong, l.hipSide);
                float reach = l.a + l.b;
                float threshold = 0.30f * reach;
                if (dist(hp[0], hp[1], l.footX, l.footY) > reach * 0.97f) err += reach;
                if (l.lost) err += reach;
                if (err > threshold && err > bestErr) {
                    bestErr = err;
                    pick = l;
                }
            }
            if (pick == null) break;
            startStep(pick, lead);
            active++;
        }

        // In Ruhe: freie Füße greifen nach Wörtern/Icons in der Nähe
        if (state == REST && active == 0) {
            regripTimer -= dt;
            if (regripTimer <= 0) {
                regripTimer = 0.18f + rnd.nextFloat() * 0.35f;
                Leg l = legs[rnd.nextInt(8)];
                if (l.grip == null && !neighbourStepping(l)) {
                    float[] rest = toWorld(l.restAlong, l.restSide);
                    float[] hp = toWorld(l.hipAlong, l.hipSide);
                    float[] out = new float[2];
                    RectF g = findGrip(l, rest[0], rest[1], hp[0], hp[1], out);
                    if (g != null) beginStep(l, out[0], out[1], g);
                }
            }
        }

        // IK für alle Beine
        for (Leg l : legs) solve(l);
    }

    private boolean neighbourStepping(Leg l) {
        for (Leg o : legs) {
            if (o == l || !o.stepping) continue;
            boolean sameSideNeighbour = o.side == l.side && Math.abs(o.index - l.index) == 1;
            boolean opposite = o.side != l.side && o.index == l.index;
            if (sameSideNeighbour || opposite) return true;
        }
        return false;
    }

    private void startStep(Leg l, float lead) {
        float[] rest = toWorld(l.restAlong, l.restSide);
        float tx = rest[0] + vx * lead, ty = rest[1] + vy * lead;
        float[] hp = toWorld(l.hipAlong, l.hipSide);
        float hx = hp[0] + vx * lead, hy = hp[1] + vy * lead;
        float[] out = new float[2];
        RectF g = findGrip(l, tx, ty, hx, hy, out);
        if (g != null) {
            tx = out[0];
            ty = out[1];
        } else {
            // kein Halt in Reichweite: Fuß ein wenig variieren, damit es organisch aussieht
            tx += (rnd.nextFloat() - 0.5f) * 8 * dp;
            ty += (rnd.nextFloat() - 0.5f) * 8 * dp;
        }
        beginStep(l, tx, ty, g);
    }

    private void beginStep(Leg l, float tx, float ty, RectF g) {
        l.fromX = l.footX;
        l.fromY = l.footY;
        l.toX = tx;
        l.toY = ty;
        l.pendingGrip = g;
        l.grip = null;
        l.t = 0;
        l.stepping = true;
    }

    /** Sucht das beste Wort/Icon nahe (dx,dy), das von der Hüfte (hx,hy) aus erreichbar ist. */
    private RectF findGrip(Leg self, float dx, float dy, float hx, float hy, float[] out) {
        float reach = self.a + self.b;
        float grabRadius = 0.55f * reach;
        float small = 22 * dp;
        float crowd = 9 * dp;
        RectF best = null;
        float bestScore = Float.MAX_VALUE;
        for (RectF a : anchors) {
            // grob vorfiltern
            if (a.right < dx - grabRadius || a.left > dx + grabRadius
                    || a.bottom < dy - grabRadius || a.top > dy + grabRadius) continue;
            float cx, cy;
            if (a.width() < small && a.height() < small) {
                cx = a.centerX();
                cy = a.centerY();
            } else {
                float ix = Math.min(3 * density, a.width() / 2), iy = Math.min(3 * density, a.height() / 2);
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
                best = a;
                out[0] = cx;
                out[1] = cy;
            }
        }
        return best;
    }

    /** Zwei-Segment-IK: Knie so legen, dass es vom Körper weg zeigt. */
    private void solve(Leg l) {
        float[] hp = toWorld(l.hipAlong, l.hipSide);
        l.hipX = hp[0];
        l.hipY = hp[1];
        float dx = l.footX - l.hipX, dy = l.footY - l.hipY;
        float d = (float) Math.hypot(dx, dy);
        if (d < 0.001f) {
            l.kneeX = l.hipX;
            l.kneeY = l.hipY;
            return;
        }
        float a = l.a, b = l.b;
        float dc = clamp(d, Math.abs(a - b) + 0.01f, a + b - 0.01f);
        float cosA = (a * a + dc * dc - b * b) / (2 * a * dc);
        float sinA = (float) Math.sqrt(Math.max(0, 1 - cosA * cosA));
        float ux = dx / d, uy = dy / d;
        float nx = -uy, ny = ux;
        float k1x = l.hipX + (ux * cosA + nx * sinA) * a, k1y = l.hipY + (uy * cosA + ny * sinA) * a;
        float k2x = l.hipX + (ux * cosA - nx * sinA) * a, k2y = l.hipY + (uy * cosA - ny * sinA) * a;
        float d1 = dist(k1x, k1y, x, y), d2 = dist(k2x, k2y, x, y);
        // Hysterese gegen Flackern
        if (l.bend > 0 && d2 > d1 + 2 * dp) l.bend = -1;
        else if (l.bend < 0 && d1 > d2 + 2 * dp) l.bend = 1;
        if (l.bend > 0) {
            l.kneeX = k1x;
            l.kneeY = k1y;
        } else {
            l.kneeX = k2x;
            l.kneeY = k2y;
        }
        // angehobenes Bein: Knie etwas weiter nach außen (wirkt wie "hoch")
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
    @Override
    protected void onDraw(Canvas c) {
        if (!placed) return;

        if (showHud) drawHud(c);

        // Schatten (wirkt wie leicht über dem Bildschirm schwebend)
        float sx = 1.6f * dp, sy = 2.6f * dp;
        for (Leg l : legs) {
            float lx = sx * (1 + l.lift * 2.5f), ly = sy * (1 + l.lift * 2.5f);
            c.drawLine(l.hipX + sx, l.hipY + sy, l.kneeX + sx * 1.6f, l.kneeY + sy * 1.6f, shadowStroke);
            c.drawLine(l.kneeX + sx * 1.6f, l.kneeY + sy * 1.6f, l.footX + lx, l.footY + ly, shadowStroke);
        }
        c.save();
        c.translate(x + sx * 1.3f, y + sy * 1.3f);
        c.rotate((float) Math.toDegrees(heading));
        drawBody(c, shadow);
        c.restore();

        // Beine
        for (Leg l : legs) {
            c.drawLine(l.hipX, l.hipY, l.kneeX, l.kneeY, femur);
            c.drawLine(l.kneeX, l.kneeY, l.footX, l.footY, tibia);
        }
        // Körper
        c.save();
        c.translate(x, y);
        c.rotate((float) Math.toDegrees(heading));
        drawBody(c, fill);
        c.drawCircle(-6 * dp, 3 * dp, 2.8f * dp, joint);
        c.restore();
        // Gelenke + Füße
        float jr = 3.1f * dp;
        for (Leg l : legs) {
            c.drawCircle(l.hipX, l.hipY, jr, joint);
            c.drawCircle(l.kneeX, l.kneeY, jr, joint);
            float half = 3.6f * dp * (1 + 0.45f * l.lift);
            r.set(l.footX - half, l.footY - half, l.footX + half, l.footY + half);
            c.drawRect(r, footFill);
            c.drawRect(r, footStroke);
        }

        if (showLabel) drawLabel(c);
    }

    private void drawBody(Canvas c, Paint p) {
        float rad = 2.5f * dp;
        // Brust / Hauptkörper
        r.set(-12 * dp, -12 * dp, 14 * dp, 12 * dp);
        c.drawRoundRect(r, rad, rad, p);
        // Kopf
        r.set(13 * dp, -7 * dp, 19 * dp, 7 * dp);
        c.drawRoundRect(r, rad, rad, p);
        // Hinterteil
        r.set(-22 * dp, -5 * dp, -11 * dp, 5 * dp);
        c.drawRoundRect(r, rad, rad, p);
    }

    private void drawHud(Canvas c) {
        RectF last = null;
        for (Leg l : legs) {
            RectF g = l.stepping ? l.pendingGrip : l.grip;
            if (g == null || g == last) continue;
            last = g;
            hud.setAlpha(l.stepping ? (int) (70 * l.t) : 110);
            float pad = 1.5f * density;
            c.drawRect(g.left - pad, g.top - pad, g.right + pad, g.bottom + pad, hud);
        }
        hud.setAlpha(255);
    }

    private void drawLabel(Canvas c) {
        String l1 = "CRAWLER/02";
        int value = Math.round(state == TRAVEL ? dist(x, y, targetX, targetY) : lastTrip);
        String l2 = value + " px";
        float pad = 4 * density;
        float lh = labelText.getTextSize() * 1.15f;
        float w = Math.max(labelText.measureText(l1), labelText.measureText(l2)) + pad * 2;
        float h = lh * 2 + pad * 1.4f;
        float lx = x + 30 * dp, ly = y - 12 * dp - h / 2;
        if (lx + w > getWidth() - 4 * density) lx = x - 30 * dp - w;
        ly = clamp(ly, 4 * density, getHeight() - h - 4 * density);
        c.drawRect(lx, ly, lx + w, ly + h, labelBg);
        c.drawText(l1, lx + pad, ly + pad * 0.6f + lh * 0.85f, labelText);
        c.drawText(l2, lx + pad, ly + pad * 0.6f + lh * 1.85f, labelText);
    }

    // ------------------------------------------------------------ Mathe
    private float[] toWorld(float along, float side) {
        float fx = (float) Math.cos(heading), fy = (float) Math.sin(heading);
        // rechts = (-fy, fx) bei y nach unten
        float[] o = new float[2];
        o[0] = x + fx * along - fy * side;
        o[1] = y + fy * along + fx * side;
        return o;
    }

    private static float dist(float ax, float ay, float bx, float by) {
        return (float) Math.hypot(ax - bx, ay - by);
    }

    private static float clamp(float v, float lo, float hi) {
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

    private static float angleDiff(float target, float current) {
        return wrap(target - current);
    }
}
