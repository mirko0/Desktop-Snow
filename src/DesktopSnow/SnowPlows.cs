using System;
using System.Collections.Generic;

namespace DesktopSnow;

/// <summary>Mali čistač snega koji sam vozi po ivici prozora ili taskbaru.</summary>
internal sealed class Plow
{
    public Surface On = null!;
    public float X;      // centar, fizički pikseli
    public int Dir;      // +1 desno, -1 levo
    public float Speed;  // px/s
    public float Scale;
    public float Time;
    public float Y => On.Rect.Top;
    public float HalfLength => 18f * Scale;
}

/// <summary>Autonomni čistači: kad se na nekoj ivici nakupi dosta snega, pojavi se čistač i očisti je.</summary>
internal sealed partial class SnowEngine
{
    private const int MaxPlows = 6;
    private float plowCheckAcc;

    public List<Plow> Plows { get; } = new();
    public bool PlowsEnabled { get; set; } = true;

    /// <summary>Pošalji čistače odmah na sve ivice na kojima ima snega.</summary>
    public void SendPlows()
    {
        foreach (var s in surfaces.Values)
            if (FillRatio(s) > 0.05f) TrySpawnPlow(s);
    }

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
        if (Plows.Count >= MaxPlows || s.Rect.Width < 200 * s.Scale || VisibleRatio(s) < 0.8f) return;
        foreach (var p in Plows) if (p.On == s) return;

        int dir = rnd.NextSingle() < 0.5f ? 1 : -1;
        var plow = new Plow
        {
            On = s,
            Dir = dir,
            Scale = s.Scale,
            Speed = (85f + rnd.NextSingle() * 30f) * s.Scale,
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
            // Prozor se pomerio ili zatvorio: čistač nestaje sa njim.
            if (!surfaces.TryGetValue(p.On.Hwnd, out var cur) || cur != p.On)
            {
                Plows.RemoveAt(i);
                continue;
            }

            p.Time += dt;
            p.X += p.Dir * p.Speed * dt;
            Clear(p);
            PushBalls(p);

            var r = p.On.Rect;
            if ((p.Dir > 0 && p.X - p.HalfLength > r.Right) || (p.Dir < 0 && p.X + p.HalfLength < r.Left))
                Plows.RemoveAt(i);
        }
    }

    /// <summary>Raonik čisti kolone ispred čistača i baca sneg napred i uvis.</summary>
    private void Clear(Plow p)
    {
        var s = p.On;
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
    private void PushBalls(Plow p)
    {
        float front = p.X + p.Dir * p.HalfLength;
        foreach (var ball in Balls)
        {
            if (ball.State != BallState.Resting || ball.On != p.On || ball.Below != null) continue;
            float edge = ball.X - p.Dir * ball.R;
            if (p.Dir > 0 ? edge < front && ball.X > p.X : edge > front && ball.X < p.X)
            {
                ball.X = front + p.Dir * ball.R;
                ball.Vx = p.Dir * p.Speed;
            }
        }
    }
}
