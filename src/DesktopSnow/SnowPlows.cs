using System;
using System.Collections.Generic;

namespace DesktopSnow;

internal enum PlowState
{
    Driving, // vozi po ivici prozora ili taskbaru
    Held,    // drži ga miš
    Falling, // pada dok ne naleti na neku ivicu
}

/// <summary>Mali čistač snega koji sam vozi po ivici prozora ili taskbaru.</summary>
internal sealed class Plow
{
    public Surface? On;
    public PlowState State;
    public float X;      // centar, fizički pikseli
    public float FreeY;  // donja ivica točkova kad ne vozi (drži ga miš ili pada)
    public float Vy;
    public int Dir;      // +1 desno, -1 levo
    public float Speed;  // px/s, za Scale = 1
    public float Scale;
    public float Time;
    /// <summary>Kamion koji je korisnik postavio: vozi tamo-amo i ostaje. Ostali prođu i odu.</summary>
    public bool Patrol;
    public float Y => State == PlowState.Driving && On != null ? On.Rect.Top : FreeY;
    public float HalfLength => 18f * Scale;
}

/// <summary>Autonomni čistači: kad se na nekoj ivici nakupi dosta snega, pojavi se čistač i očisti je.</summary>
internal sealed partial class SnowEngine
{
    private const int MaxAutoPlows = 6;
    private const int MaxPlows = 16;
    private float plowCheckAcc;
    private Plow? heldPlow;
    private float plowLastX;

    public List<Plow> Plows { get; } = new();
    public bool PlowsEnabled { get; set; } = true;
    public Plow? HeldPlow => heldPlow;

    /// <summary>Pošalji čistače odmah na sve ivice na kojima ima snega.</summary>
    public void SendPlows()
    {
        foreach (var s in surfaces.Values)
            if (FillRatio(s) > 0.05f) TrySpawnPlow(s);
    }

    public void RemovePlows()
    {
        Plows.Clear();
        heldPlow = null;
    }

    // ---- Prevlačenje mišem -------------------------------------------------------------

    /// <summary>Kamion pod kursorem (najgornji), ili null.</summary>
    public Plow? PlowAt(float x, float y)
    {
        for (int i = Plows.Count - 1; i >= 0; i--)
        {
            var p = Plows[i];
            float pad = 4f * p.Scale;
            if (MathF.Abs(x - p.X) <= p.HalfLength + pad && y >= p.Y - 22f * p.Scale && y <= p.Y + pad)
                return p;
        }
        return null;
    }

    /// <summary>Novi kamion koji odmah drži miš (izvučen iz menija).</summary>
    public void SpawnHeldPlow(float x, float y)
    {
        while (Plows.Count >= MaxPlows) Plows.RemoveAt(0);
        float s = ScaleAt(x, y);
        var p = new Plow
        {
            Dir = 1,
            Scale = s,
            Speed = 95f,
            Patrol = true,
        };
        Plows.Add(p);
        GrabPlow(p, x, y);
    }

    public void GrabPlow(Plow p, float x, float y)
    {
        p.State = PlowState.Held;
        p.On = null;
        p.Patrol = true;
        p.Vy = 0;
        heldPlow = p;
        plowLastX = x;
        MoveHeldPlow(x, y);
    }

    public void MoveHeldPlow(float x, float y)
    {
        var p = heldPlow;
        if (p == null) return;
        float dx = x - plowLastX;
        plowLastX = x;
        if (MathF.Abs(dx) > 1f) p.Dir = dx > 0 ? 1 : -1;
        p.Scale = ScaleAt(x, y);
        p.X = x;
        p.FreeY = y + 8f * p.Scale; // kursor je otprilike na sredini kamiona
    }

    public void DropPlow()
    {
        if (heldPlow == null) return;
        heldPlow.State = PlowState.Falling;
        heldPlow.Vy = 0;
        heldPlow = null;
    }

    // ---- Automatski čistači ------------------------------------------------------------

    private static float FillRatio(Surface s)
    {
        float sum = 0;
        int visible = 0;
        for (int c = 0; c < s.Cols; c++)
        {
            if (!s.Visible[c]) continue;
            visible++;
            sum += s.H[c];
        }
        return visible == 0 || s.MaxPx <= 0 ? 0 : sum / visible / s.MaxPx;
    }

    private static float VisibleRatio(Surface s)
    {
        int visible = 0;
        for (int c = 0; c < s.Cols; c++) if (s.Visible[c]) visible++;
        return s.Cols == 0 ? 0 : (float)visible / s.Cols;
    }

    private void TrySpawnPlow(Surface s)
    {
        int autos = 0;
        foreach (var p in Plows)
        {
            if (p.On == s) return;
            if (!p.Patrol) autos++;
        }
        if (autos >= MaxAutoPlows || Plows.Count >= MaxPlows) return;
        if (s.Rect.Width < 200 * s.Scale || VisibleRatio(s) < 0.8f) return;

        int dir = rnd.NextSingle() < 0.5f ? 1 : -1;
        var plow = new Plow
        {
            On = s,
            Dir = dir,
            Scale = s.Scale,
            Speed = 85f + rnd.NextSingle() * 30f,
        };
        // Ulazi spolja, sa suprotnog kraja od pravca kretanja.
        plow.X = dir > 0 ? s.Rect.Left - plow.HalfLength : s.Rect.Right + plow.HalfLength;
        Plows.Add(plow);
    }

    private void UpdatePlows(float dt)
    {
        if (PlowsEnabled)
        {
            plowCheckAcc += dt;
            if (plowCheckAcc >= 2f)
            {
                plowCheckAcc = 0;
                foreach (var s in surfaces.Values)
                    if (FillRatio(s) > 0.55f) TrySpawnPlow(s);
            }
        }

        for (int i = Plows.Count - 1; i >= 0; i--)
        {
            var p = Plows[i];
            p.Time += dt;
            switch (p.State)
            {
                case PlowState.Held:
                    break;
                case PlowState.Falling:
                    if (!UpdateFallingPlow(p, dt)) Plows.RemoveAt(i);
                    break;
                case PlowState.Driving:
                    if (!UpdateDrivingPlow(p, dt)) Plows.RemoveAt(i);
                    break;
            }
        }
    }

    /// <summary>Vraća false kad kamion treba ukloniti.</summary>
    private bool UpdateDrivingPlow(Plow p, float dt)
    {
        var on = p.On!;
        if (!surfaces.TryGetValue(on.Hwnd, out var cur) || cur != on)
        {
            // Prozor se pomerio ili zatvorio: postavljeni kamion pada, prolazni nestaje.
            if (!p.Patrol) return false;
            p.FreeY = on.Rect.Top;
            p.On = null;
            p.State = PlowState.Falling;
            p.Vy = 0;
            return true;
        }

        p.Scale = on.Scale;
        p.X += p.Dir * p.Speed * p.Scale * dt;
        var r = on.Rect;

        if (p.Patrol)
        {
            // Vozi tamo-amo po svojoj ivici.
            float min = r.Left + p.HalfLength, max = r.Right - p.HalfLength;
            if (max <= min) p.X = (r.Left + r.Right) / 2f;
            else if (p.X > max) { p.X = max; p.Dir = -1; }
            else if (p.X < min) { p.X = min; p.Dir = 1; }
        }
        else if ((p.Dir > 0 && p.X - p.HalfLength > r.Right) || (p.Dir < 0 && p.X + p.HalfLength < r.Left))
        {
            return false;
        }

        ClearSnow(p, on);
        PushBalls(p, on);
        return true;
    }

    private bool UpdateFallingPlow(Plow p, float dt)
    {
        float prev = p.FreeY;
        p.Vy = MathF.Min(p.Vy + 1800f * p.Scale * dt, 1500f * p.Scale);
        p.FreeY += p.Vy * dt;

        Surface? best = null;
        foreach (var s in surfaces.Values)
        {
            var r = s.Rect;
            if (p.X < r.Left || p.X >= r.Right) continue;
            int c = (int)((p.X - r.Left) / s.ColPx);
            if ((uint)c >= (uint)s.Cols || !s.Visible[c]) continue;
            if (prev <= r.Top + 1f && p.FreeY >= r.Top && (best == null || r.Top < best.Rect.Top)) best = s;
        }
        if (best != null)
        {
            p.On = best;
            p.State = PlowState.Driving;
            p.Scale = best.Scale;
            p.Vy = 0;
            return true;
        }

        int m = MonitorAt((int)p.X, (int)MathF.Min(p.FreeY, int.MaxValue / 2));
        return m >= 0 || p.FreeY < MaxBottom();
    }

    /// <summary>Raonik čisti kolone ispred čistača i baca sneg napred i uvis.</summary>
    private void ClearSnow(Plow p, Surface s)
    {
        var r = s.Rect;
        float front = p.X + p.Dir * p.HalfLength;
        float a = MathF.Min(front, front + p.Dir * 5f * p.Scale);
        float b = MathF.Max(front, front + p.Dir * 5f * p.Scale);
        int c0 = Math.Max(0, (int)((a - r.Left) / s.ColPx));
        int c1 = Math.Min(s.Cols - 1, (int)((b - r.Left) / s.ColPx));

        for (int c = c0; c <= c1; c++)
        {
            float h = s.H[c];
            if (h < 0.4f) continue;
            s.H[c] = h * 0.08f;
            int n = Math.Clamp((int)(h / (4f * s.Scale)), 0, 2);
            if (n == 0 && rnd.NextSingle() < 0.5f) n = 1;
            for (int k = 0; k < n; k++)
            {
                AddChunk(r.Left + (c + rnd.NextSingle()) * s.ColPx, r.Top - rnd.NextSingle() * h,
                    p.Dir * (120f + rnd.NextSingle() * 160f) * s.Scale,
                    -(120f + rnd.NextSingle() * 220f) * s.Scale,
                    s.Scale, s.Hwnd);
            }
        }
    }

    /// <summary>Grudve i sneška na putu čistač gura ispred sebe (pa i preko ivice).</summary>
    private void PushBalls(Plow p, Surface s)
    {
        float front = p.X + p.Dir * p.HalfLength;
        foreach (var ball in Balls)
        {
            if (ball.State != BallState.Resting || ball.On != s || ball.Below != null) continue;
            float edge = ball.X - p.Dir * ball.R;
            if (p.Dir > 0 ? edge < front && ball.X > p.X : edge > front && ball.X < p.X)
            {
                ball.X = front + p.Dir * ball.R;
                ball.Vx = p.Dir * p.Speed * p.Scale;
            }
        }
    }
}
