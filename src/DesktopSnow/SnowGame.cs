using System;
using System.Collections.Generic;

namespace DesktopSnow;

internal enum BallState
{
    Held,    // drži ga miš
    Falling, // pada ili leti
    Resting, // stoji na ivici prozora, taskbaru ili na drugoj grudvi
}

/// <summary>Grudva. Tri naslagane grudve (od veće ka manjoj) su sneško.</summary>
internal sealed class Snowball
{
    public float X, Y, R, Vx, Vy, Angle, Scale;
    public BallState State;
    public Surface? On;      // površina na kojoj stoji
    public Snowball? Below;  // grudva na kojoj stoji
    public bool Removed;
}

/// <summary>Režim igre: grudve, kotrljanje, sneško i lopata.</summary>
internal sealed partial class SnowEngine
{
    private const int MaxBalls = 40;

    private Snowball? held;
    private float lastCx, lastCy, mouseVx, mouseVy;
    private bool hasLastCursor, leftWasDown, rightWasDown;

    public List<Snowball> Balls { get; } = new();
    public bool GameMode { get; private set; }

    public void SetGameMode(bool on)
    {
        GameMode = on;
        if (!on)
        {
            if (held != null) Release();
            hasLastCursor = leftWasDown = rightWasDown = false;
        }
    }

    private void ClearGame()
    {
        Balls.Clear();
        held = null;
    }

    public bool HasBallOnTop(Snowball b)
    {
        foreach (var o in Balls)
            if (o.Below == b && !o.Removed) return true;
        return false;
    }

    /// <summary>Grudva je glava sneška ako stoji na dve grudve.</summary>
    public static bool IsSnowmanHead(Snowball b) =>
        b.State == BallState.Resting && b.Below is { State: BallState.Resting, Below.State: BallState.Resting };

    public static bool IsSnowmanBody(Snowball b, List<Snowball> balls)
    {
        if (b.State != BallState.Resting || b.Below is not { State: BallState.Resting }) return false;
        foreach (var o in balls)
            if (o.Below == b && IsSnowmanHead(o)) return true;
        return false;
    }

    // ---- Unos mišem (koordinate u fizičkim pikselima) -----------------------------------

    public void GameInput(float cx, float cy, bool left, bool right, float dt)
    {
        if (Monitors.Count == 0) return;

        if (hasLastCursor && dt > 0)
        {
            mouseVx = mouseVx * 0.5f + (cx - lastCx) / dt * 0.5f;
            mouseVy = mouseVy * 0.5f + (cy - lastCy) / dt * 0.5f;
        }
        lastCx = cx; lastCy = cy; hasLastCursor = true;

        float s = ScaleAt(cx, cy);

        if (left)
        {
            if (held == null && !leftWasDown) StartGrab(cx, cy, s);
            if (held != null) DragHeld(cx, cy);
        }
        else if (held != null)
        {
            Release();
        }
        leftWasDown = left;

        if (right) Shovel(cx, cy, s, firstPress: !rightWasDown);
        rightWasDown = right;
    }

    private Snowball? BallAt(float x, float y)
    {
        // Najgornja grudva pod kursorem (poslednje dodata se crta preko ostalih).
        for (int i = Balls.Count - 1; i >= 0; i--)
        {
            var b = Balls[i];
            float dx = x - b.X, dy = y - b.Y;
            if (dx * dx + dy * dy <= b.R * b.R * 1.1f) return b;
        }
        return null;
    }

    private void StartGrab(float cx, float cy, float s)
    {
        var hit = BallAt(cx, cy);
        if (hit != null)
        {
            hit.Below = null;
            hit.On = null;
            hit.State = BallState.Held;
            held = hit;
            return;
        }

        // Nova grudva od snega pod kursorem.
        if (!FindSnowAt(cx, cy, s, out var surf, out int col)) return;
        int rc = Math.Max(1, (int)MathF.Ceiling(7f * s / surf.ColPx));
        float taken = TakeSnow(surf, col, rc, float.MaxValue);
        float area = taken * surf.ColPx * 0.9f;
        if (area < 12f * s * s) return;

        float r = Math.Clamp(MathF.Sqrt(area / MathF.PI), 4f * s, 14f * s);
        var ball = new Snowball { X = cx, Y = cy, R = r, Scale = s, State = BallState.Held };
        Balls.Add(ball);
        held = ball;
        TrimBalls();
    }

    private void DragHeld(float cx, float cy)
    {
        var b = held!;
        float dx = cx - b.X;
        b.X = cx;
        b.Y = cy;
        b.Angle += dx / MathF.Max(b.R, 1f);

        // Valjanje: kad je kursor blizu snega, grudva legne na njega, kotrlja se i raste.
        if (SurfaceUnder(b, out var surf, out int col, out float sy))
        {
            float bottom = b.Y + b.R;
            if (bottom >= sy - 28f * b.Scale && bottom <= surf.Rect.Top + b.R * 0.6f)
            {
                b.Y = sy - b.R * 0.85f; // grudva leži na snegu
                if (MathF.Abs(dx) > 0.1f) Grow(b, surf, col, MathF.Abs(dx));
            }
        }
    }

    private void Release()
    {
        var b = held!;
        held = null;
        float max = 1600f * b.Scale;
        b.Vx = Math.Clamp(mouseVx, -max, max);
        b.Vy = Math.Clamp(mouseVy, -max, max);
        b.State = BallState.Falling;
    }

    private void Grow(Snowball b, Surface surf, int col, float distance)
    {
        int rc = Math.Max(1, (int)(b.R * 0.7f / surf.ColPx));
        float taken = TakeSnow(surf, col, rc, distance * 1.2f);
        if (taken <= 0) return;
        // Grudva skupi više snega nego što se vidi na ivici (sabije ga), pa vidno raste.
        float area = MathF.PI * b.R * b.R + taken * surf.ColPx * 2.2f;
        b.R = MathF.Min(MathF.Sqrt(area / MathF.PI), 120f * b.Scale);
    }

    /// <summary>Lopata: desni klik čisti sneg oko kursora i baca ga, a grudvu razbija.</summary>
    private void Shovel(float cx, float cy, float s, bool firstPress)
    {
        if (firstPress && BallAt(cx, cy) is { } ball)
        {
            Smash(ball);
            return;
        }

        float reach = 16f * s;
        foreach (var surf in surfaces.Values)
        {
            var r = surf.Rect;
            if (cx + reach < r.Left || cx - reach > r.Right) continue;
            if (cy < r.Top - surf.MaxPx - 20f * s || cy > r.Top + 12f * s) continue;

            int c0 = Math.Max(0, (int)((cx - reach - r.Left) / surf.ColPx));
            int c1 = Math.Min(surf.Cols - 1, (int)((cx + reach - r.Left) / surf.ColPx));
            for (int c = c0; c <= c1; c++)
            {
                float h = surf.H[c];
                if (!surf.Visible[c] || h < 0.5f) continue;
                surf.H[c] = 0;

                int n = Math.Clamp((int)(h / (3f * surf.Scale)), 1, 3);
                for (int k = 0; k < n; k++)
                {
                    float dir = MathF.Abs(mouseVx) > 50f ? MathF.Sign(mouseVx) : (rnd.NextSingle() < 0.5f ? -1f : 1f);
                    AddChunk(r.Left + (c + rnd.NextSingle()) * surf.ColPx, r.Top - rnd.NextSingle() * h,
                        dir * (80f + rnd.NextSingle() * 220f) * surf.Scale + mouseVx * 0.3f,
                        -(180f + rnd.NextSingle() * 260f) * surf.Scale,
                        surf.Scale, surf.Hwnd);
                }
            }
        }
    }

    private void Smash(Snowball b)
    {
        b.Removed = true;
        Balls.Remove(b);
        if (held == b) held = null;

        int n = Math.Clamp((int)(b.R / b.Scale * 2f), 8, 60);
        for (int k = 0; k < n; k++)
        {
            float a = rnd.NextSingle() * MathF.Tau;
            float d = rnd.NextSingle() * b.R;
            AddChunk(b.X + MathF.Cos(a) * d, b.Y + MathF.Sin(a) * d,
                MathF.Cos(a) * (60f + rnd.NextSingle() * 200f) * b.Scale,
                -(100f + rnd.NextSingle() * 250f) * b.Scale, b.Scale, IntPtr.Zero);
        }
    }

    private void AddChunk(float x, float y, float vx, float vy, float s, IntPtr from)
    {
        if (Flakes.Count >= MaxFlakes * 3) return;
        int m = MonitorAt((int)x, (int)y);
        if (m < 0) m = 0;
        Flakes.Add(new Flake
        {
            X = x, Y = y, Vx = vx, Vy = vy,
            R = (1.1f + rnd.NextSingle() * 1.6f) * s,
            Alpha = 0.95f, Depth = 1f, Scale = s,
            Chunk = true, CanLand = true,
            Monitor = m, FromHwnd = from,
        });
    }

    private void TrimBalls()
    {
        while (Balls.Count > MaxBalls)
        {
            var oldest = Balls[0];
            if (oldest == held) break;
            Smash(oldest);
        }
    }

    // ---- Pomoćne funkcije za sneg na površinama -----------------------------------------

    private bool FindSnowAt(float x, float y, float s, out Surface surf, out int col)
    {
        surf = null!;
        col = 0;
        float best = float.MaxValue;
        foreach (var o in surfaces.Values)
        {
            var r = o.Rect;
            if (x < r.Left || x >= r.Right) continue;
            int c = (int)((x - r.Left) / o.ColPx);
            if ((uint)c >= (uint)o.Cols || !o.Visible[c] || o.H[c] < 1.5f * o.Scale) continue;

            float sy = r.Top - o.H[c];
            if (y < sy - 16f * s || y > r.Top + 10f * s) continue;
            float d = MathF.Abs(y - sy);
            if (d < best) { best = d; surf = o; col = c; }
        }
        return best < float.MaxValue;
    }

    /// <summary>Uzima sneg iz kolona oko <paramref name="col"/>, najviše <paramref name="max"/> ukupne visine.</summary>
    private static float TakeSnow(Surface s, int col, int radiusCols, float max)
    {
        float taken = 0;
        int c0 = Math.Max(0, col - radiusCols), c1 = Math.Min(s.Cols - 1, col + radiusCols);
        float perCol = max / (c1 - c0 + 1);
        for (int c = c0; c <= c1 && taken < max; c++)
        {
            if (!s.Visible[c]) continue;
            float t = MathF.Min(s.H[c] * 0.85f, perCol);
            s.H[c] -= t;
            taken += t;
        }
        return taken;
    }

    /// <summary>Najviša površina ispod centra grudve (vrh snega na njoj u <paramref name="sy"/>).</summary>
    private bool SurfaceUnder(Snowball b, out Surface surf, out int col, out float sy)
    {
        surf = null!;
        col = 0;
        sy = float.MaxValue;
        foreach (var o in surfaces.Values)
        {
            var r = o.Rect;
            if (b.X < r.Left || b.X >= r.Right) continue;
            int c = (int)((b.X - r.Left) / o.ColPx);
            if ((uint)c >= (uint)o.Cols || !o.Visible[c]) continue;
            float top = r.Top - o.H[c] * 0.6f;
            // Samo površine ispod (ili u visini) grudve.
            if (top < b.Y - b.R * 0.5f || top >= sy) continue;
            sy = top; surf = o; col = c;
        }
        return surf != null;
    }

    // ---- Fizika grudvi ------------------------------------------------------------------

    private void UpdateBalls(float dt)
    {
        for (int i = Balls.Count - 1; i >= 0; i--)
        {
            if (i >= Balls.Count) continue;
            var b = Balls[i];
            switch (b.State)
            {
                case BallState.Held:
                    break;
                case BallState.Falling:
                    UpdateFalling(b, dt);
                    break;
                case BallState.Resting:
                    UpdateResting(b, dt);
                    break;
            }

            if (b.Removed || b.State == BallState.Held) continue;
            int m = MonitorAt((int)b.X, (int)MathF.Min(b.Y, int.MaxValue / 2));
            bool gone = m < 0
                ? b.Y - b.R > MaxBottom() || b.X < virtLeft - 500 || b.X > virtRight + 500
                : b.Y - b.R > Monitors[m].Bounds.Bottom;
            if (gone)
            {
                b.Removed = true;
                Balls.RemoveAt(i);
            }
        }
    }

    private int MaxBottom()
    {
        int bottom = int.MinValue;
        foreach (var m in Monitors) bottom = Math.Max(bottom, m.Bounds.Bottom);
        return bottom;
    }

    private void UpdateFalling(Snowball b, float dt)
    {
        float prevBottom = b.Y + b.R;
        b.Vy = MathF.Min(b.Vy + 1800f * b.Scale * dt, 1500f * b.Scale);
        b.Vx *= 1f - 0.3f * dt;
        b.X += b.Vx * dt;
        b.Y += b.Vy * dt;
        b.Angle += b.Vx * dt / MathF.Max(b.R, 1f);
        if (b.Vy < 0) return; // još leti nagore

        // Pada na drugu grudvu: slaže se ako nije veća od nje.
        foreach (var o in Balls)
        {
            if (o == b || o.State != BallState.Resting || o.Removed) continue;
            float top = o.Y - o.R;
            if (MathF.Abs(b.X - o.X) > o.R * 0.75f || prevBottom > top + 2f || b.Y + b.R < top) continue;

            if (b.R <= o.R * 1.1f && !HasBallOnTop(o))
            {
                b.Below = o;
                b.State = BallState.Resting;
                b.Vx = b.Vy = 0;
                b.X = o.X;
                b.Y = o.Y - o.R - b.R * 0.8f;
                if (IsSnowmanHead(b)) Celebrate(b);
                return;
            }

            // Prevelika ili mesto zauzeto: odbije se u stranu.
            b.Vx = (b.X >= o.X ? 1f : -1f) * 160f * b.Scale;
            b.Vy = -MathF.Abs(b.Vy) * 0.25f;
            return;
        }

        // Pada na ivicu prozora ili na tlo.
        Surface? best = null;
        float bestY = float.MaxValue;
        foreach (var s in surfaces.Values)
        {
            var r = s.Rect;
            if (b.X < r.Left || b.X >= r.Right) continue;
            int c = (int)((b.X - r.Left) / s.ColPx);
            if ((uint)c >= (uint)s.Cols || !s.Visible[c]) continue;
            float sy = r.Top - s.H[c] * 0.6f;
            if (prevBottom <= sy + 1f && b.Y + b.R >= sy && sy < bestY) { best = s; bestY = sy; }
        }
        if (best != null)
        {
            b.State = BallState.Resting;
            b.On = best;
            b.Y = bestY - b.R;
            b.Vy = 0;
            b.Vx *= 0.6f;
        }
    }

    private void UpdateResting(Snowball b, float dt)
    {
        if (b.Below != null)
        {
            if (b.Below.Removed || b.Below.State != BallState.Resting)
            {
                b.Below = null;
                b.State = BallState.Falling;
                b.Vy = 0;
                return;
            }
            b.X = b.Below.X;
            b.Y = b.Below.Y - b.Below.R - b.R * 0.8f;
            return;
        }

        var on = b.On;
        if (on == null || !surfaces.TryGetValue(on.Hwnd, out var cur) || cur != on)
        {
            // Prozor se pomerio, zatvorio ili minimizovao: grudva pada.
            b.On = null;
            b.State = BallState.Falling;
            b.Vy = 0;
            return;
        }

        var r = on.Rect;
        if (MathF.Abs(b.Vx) > 0.5f)
        {
            float dx = b.Vx * dt;
            b.X += dx;
            b.Angle += dx / MathF.Max(b.R, 1f);
            b.Vx *= MathF.Max(0f, 1f - 2.2f * dt);
            if (MathF.Abs(b.Vx) < 6f * b.Scale) b.Vx = 0;

            if (b.X < r.Left || b.X >= r.Right)
            {
                // Otkotrljala se preko ivice.
                b.On = null;
                b.State = BallState.Falling;
                b.Vy = 0;
                return;
            }

            int gc = (int)((b.X - r.Left) / on.ColPx);
            if ((uint)gc < (uint)on.Cols) Grow(b, on, gc, MathF.Abs(dx));
        }

        int c = Math.Clamp((int)((b.X - r.Left) / on.ColPx), 0, on.Cols - 1);
        b.Y = r.Top - on.H[c] * 0.6f - b.R;
    }

    /// <summary>Mali vatromet od pahulja kad se napravi sneško.</summary>
    private void Celebrate(Snowball head)
    {
        for (int k = 0; k < 40; k++)
        {
            float a = -MathF.PI / 2 + (rnd.NextSingle() - 0.5f) * 2.2f;
            float v = (150f + rnd.NextSingle() * 250f) * head.Scale;
            AddChunk(head.X, head.Y - head.R, MathF.Cos(a) * v, MathF.Sin(a) * v, head.Scale, IntPtr.Zero);
        }
    }
}
