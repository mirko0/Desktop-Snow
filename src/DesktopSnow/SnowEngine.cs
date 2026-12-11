using System;
using System.Collections.Generic;

namespace DesktopSnow;

/// <summary>Jedna pahulja. Sve koordinate su u fizičkim pikselima virtuelnog ekrana.</summary>
internal sealed class Flake
{
    public float X, Y, Vx, Vy, R;
    public float Phase, SwayAmp, SwayFreq;
    public float Depth;   // 0 = daleko (sitna, spora), 1 = blizu (krupna, brza)
    public float Alpha;
    public float Scale;   // DPI faktor monitora na kom je nastala
    public bool CanLand;  // daleke pahulje "prolaze" iza prozora
    public bool Chunk;    // grudvica koja otpada sa prozora
    public int Monitor;
    public IntPtr FromHwnd;
}

/// <summary>Gornja ivica prozora (ili taskbara) na kojoj se skuplja sneg.</summary>
internal sealed class Surface
{
    public IntPtr Hwnd;
    public Native.RECT Rect;
    public int Monitor;
    public float Scale;
    public int ColPx;          // širina jedne kolone visinske mape u pikselima
    public float[] H = [];     // visina snega po koloni (px)
    public bool[] Visible = []; // kolona nije prekrivena drugim prozorom
    public float MaxPx;
    public float MaxMul = 1f;
    /// <summary>"Tlo": taskbar na dnu ekrana ili sama donja ivica ekrana. Tu pada sav sneg.</summary>
    public bool IsGround;
    public bool Seen;
    public int Cols => H.Length;
}

internal sealed partial class SnowEngine
{
    private readonly Random rnd = new();
    private readonly Dictionary<IntPtr, Surface> surfaces = new();
    private readonly List<IntPtr> removeBuffer = new();
    private float[] spawnAcc = [];
    private float time;
    private int virtLeft, virtRight;
    private Intensity intensity = Intensity.Srednje;

    public List<MonitorInfo> Monitors { get; private set; } = new();
    /// <summary>Tekst sa FPS/CPU podacima; null kad je prikaz isključen.</summary>
    public string? StatsText { get; set; }
    public List<Flake> Flakes { get; } = new(2048);
    public Dictionary<IntPtr, Surface>.ValueCollection Surfaces => surfaces.Values;

    // ---- Jačina snega -------------------------------------------------------------------

    private float SpawnPerKDip => intensity switch { Intensity.Slabo => 14f, Intensity.Mecava => 120f, _ => 40f };
    private int MaxFlakes => intensity switch { Intensity.Slabo => 300, Intensity.Mecava => 1600, _ => 700 };
    private float SpeedMul => intensity switch { Intensity.Mecava => 1.45f, _ => 1f };
    private float SizeMul => intensity switch { Intensity.Mecava => 0.9f, _ => 1f };
    private float WindAmp => intensity switch { Intensity.Slabo => 8f, Intensity.Mecava => 70f, _ => 18f };
    private float WindBase => intensity switch { Intensity.Mecava => 35f, _ => 0f };
    private float MaxPileDip => intensity switch { Intensity.Slabo => 7f, Intensity.Mecava => 20f, _ => 12f };
    private const float LandChance = 0.6f;

    public Intensity Intensity
    {
        get => intensity;
        set
        {
            intensity = value;
            foreach (var s in surfaces.Values)
            {
                s.MaxPx = MaxPileDip * s.MaxMul * s.Scale;
                for (int i = 0; i < s.Cols; i++) s.H[i] = MathF.Min(s.H[i], s.MaxPx);
            }
        }
    }

    // ---- Monitori -----------------------------------------------------------------------

    public void SetMonitors(List<MonitorInfo> monitors)
    {
        Monitors = monitors;
        spawnAcc = new float[monitors.Count];
        virtLeft = int.MaxValue; virtRight = int.MinValue;
        foreach (var m in monitors)
        {
            virtLeft = Math.Min(virtLeft, m.Bounds.Left);
            virtRight = Math.Max(virtRight, m.Bounds.Right);
        }
        Clear();
    }

    public bool SameMonitors(List<MonitorInfo> other)
    {
        if (other.Count != Monitors.Count) return false;
        for (int i = 0; i < other.Count; i++)
        {
            var a = other[i]; var b = Monitors[i];
            if (!a.Bounds.Equals(b.Bounds) || MathF.Abs(a.Scale - b.Scale) > 0.01f) return false;
        }
        return true;
    }

    private int MonitorAt(int x, int y)
    {
        for (int i = 0; i < Monitors.Count; i++)
            if (Monitors[i].Bounds.Contains(x, y)) return i;
        return -1;
    }

    public void Clear()
    {
        Flakes.Clear();
        surfaces.Clear();
        ClearGame();
        Plows.Clear();
    }

    private float ScaleAt(float x, float y)
    {
        int m = MonitorAt((int)x, (int)y);
        return m >= 0 ? Monitors[m].Scale : Monitors.Count > 0 ? Monitors[0].Scale : 1f;
    }

    // ---- Skeniranje prozora -------------------------------------------------------------

    /// <summary>Osvežava listu površina (ivice prozora). Poziva se ~10 puta u sekundi.</summary>
    public void Rescan()
    {
        if (Monitors.Count == 0) return;

        foreach (var m in Monitors)
            m.Paused = WindowScanner.IsForegroundFullscreen(m.Bounds);

        var wins = WindowScanner.Scan();
        foreach (var s in surfaces.Values) s.Seen = false;

        for (int i = 0; i < wins.Count; i++)
        {
            var w = wins[i];
            if (w.IsTaskbar) continue; // taskbar je "tlo", obrađuje se ispod
            var r = w.Rect;
            int mi = MonitorAt((r.Left + r.Right) / 2, r.Top);
            if (mi < 0) continue;

            var mb = Monitors[mi].Bounds;
            // Maksimizovani prozori (ivica na vrhu ekrana) i prozori ispod ekrana ne skupljaju sneg.
            if (r.Top <= mb.Top + 3 || r.Top >= mb.Bottom - 20 || r.Width < 100) continue;

            if (!surfaces.TryGetValue(w.Hwnd, out var s) ||
                s.Rect.Left != r.Left || s.Rect.Top != r.Top || s.Rect.Right != r.Right)
            {
                // Prozor se pomerio ili promenio širinu: sneg pada sa stare pozicije.
                if (s != null) Dump(s);
                s = NewSurface(w.Hwnd, r, mi);
                surfaces[w.Hwnd] = s;
            }

            s.Rect = r;
            s.Seen = true;
            ComputeVisibility(s, wins, i);
        }

        UpdateGround(wins);

        // Zatvoreni, minimizovani ili maksimizovani prozori: sneg otpada.
        removeBuffer.Clear();
        foreach (var kv in surfaces)
            if (!kv.Value.Seen) removeBuffer.Add(kv.Key);
        foreach (var h in removeBuffer)
        {
            Dump(surfaces[h]);
            surfaces.Remove(h);
        }
    }

    /// <summary>
    /// Za svaki monitor: tlo je taskbar ako je na dnu i vidljiv, inače donja ivica ekrana.
    /// Na tlu se sneg gomila i kad je prozor maksimizovan.
    /// </summary>
    private void UpdateGround(List<WinInfo> wins)
    {
        for (int m = 0; m < Monitors.Count; m++)
        {
            var mb = Monitors[m].Bounds;
            int tbIndex = -1;
            for (int i = 0; i < wins.Count; i++)
            {
                var w = wins[i];
                if (!w.IsTaskbar) continue;
                var r = w.Rect;
                if (r.Left < mb.Right && r.Right > mb.Left && r.Bottom >= mb.Bottom - 2 &&
                    r.Top > mb.Top + mb.Height / 2 && r.Top < mb.Bottom - 4 && r.Width >= mb.Width / 2)
                {
                    tbIndex = i;
                    break;
                }
            }

            IntPtr key;
            Native.RECT rect;
            if (tbIndex >= 0)
            {
                key = wins[tbIndex].Hwnd;
                rect = wins[tbIndex].Rect;
                rect.Left = Math.Max(rect.Left, mb.Left);
                rect.Right = Math.Min(rect.Right, mb.Right);
            }
            else
            {
                key = new IntPtr(-1000 - m); // nema taskbara (auto-hide): donja ivica ekrana
                rect = new Native.RECT { Left = mb.Left, Top = mb.Bottom, Right = mb.Right, Bottom = mb.Bottom + 1 };
            }

            if (!surfaces.TryGetValue(key, out var s) ||
                s.Rect.Left != rect.Left || s.Rect.Top != rect.Top || s.Rect.Right != rect.Right)
            {
                if (s != null) Dump(s);
                s = NewSurface(key, rect, m, 1.5f);
                s.IsGround = true;
                surfaces[key] = s;
            }
            s.Rect = rect;
            s.Seen = true;
            if (tbIndex >= 0) ComputeVisibility(s, wins, tbIndex);
            else Array.Fill(s.Visible, true);
        }
    }

    private Surface NewSurface(IntPtr hwnd, Native.RECT r, int monitor, float maxMul = 1f)
    {
        float scale = Monitors[monitor].Scale;
        int colPx = Math.Max(2, (int)MathF.Round(3f * scale));
        int cols = Math.Max(1, (r.Width + colPx - 1) / colPx);
        return new Surface
        {
            Hwnd = hwnd,
            Rect = r,
            Monitor = monitor,
            Scale = scale,
            ColPx = colPx,
            H = new float[cols],
            Visible = new bool[cols],
            MaxMul = maxMul,
            MaxPx = MaxPileDip * maxMul * scale,
        };
    }

    /// <summary>Delovi gornje ivice koje prekrivaju prozori iznad u z-orderu nisu vidljivi.</summary>
    private static void ComputeVisibility(Surface s, List<WinInfo> wins, int index)
    {
        Array.Fill(s.Visible, true);
        int top = s.Rect.Top;
        float reach = s.MaxPx * 0.6f;
        for (int j = 0; j < index; j++)
        {
            var o = wins[j].Rect;
            if (o.Right <= s.Rect.Left || o.Left >= s.Rect.Right) continue;
            if (o.Top > top || o.Bottom <= top - reach) continue;

            int c0 = Math.Max(0, (o.Left - s.Rect.Left) / s.ColPx);
            int c1 = Math.Min(s.Cols - 1, (o.Right - s.Rect.Left - 1) / s.ColPx);
            for (int c = c0; c <= c1; c++) s.Visible[c] = false;
        }
    }

    /// <summary>Sneg sa površine pretvara u grudvice koje padaju.</summary>
    private void Dump(Surface s)
    {
        int limit = MaxFlakes * 2;
        for (int c = 0; c < s.Cols; c++)
        {
            float h = s.H[c];
            if (!s.Visible[c] || h < 0.8f * s.Scale) continue;

            int n = Math.Clamp((int)(h / (2.5f * s.Scale)), 1, 4);
            for (int k = 0; k < n; k++)
            {
                if (Flakes.Count >= limit) return;
                Flakes.Add(new Flake
                {
                    X = s.Rect.Left + (c + rnd.NextSingle()) * s.ColPx,
                    Y = s.Rect.Top - rnd.NextSingle() * h,
                    Vx = (rnd.NextSingle() - 0.5f) * 30f * s.Scale,
                    Vy = rnd.NextSingle() * 40f * s.Scale,
                    R = (1.1f + rnd.NextSingle() * 1.5f) * s.Scale,
                    Alpha = 0.95f,
                    Depth = 1f,
                    Scale = s.Scale,
                    Chunk = true,
                    CanLand = true,
                    Monitor = s.Monitor < Monitors.Count ? s.Monitor : 0,
                    FromHwnd = s.Hwnd,
                });
            }
        }
    }

    /// <summary>"Otresi sneg": sav nagomilani sneg pada sa prozora.</summary>
    public void ShakeOff()
    {
        foreach (var s in surfaces.Values)
        {
            Dump(s);
            Array.Clear(s.H);
        }
    }

    // ---- Animacija ----------------------------------------------------------------------

    public void Update(float dt)
    {
        if (Monitors.Count == 0) return;
        time += dt;

        float wind = WindBase + WindAmp * (0.6f * MathF.Sin(time * 0.13f) + 0.4f * MathF.Sin(time * 0.37f + 1.3f));
        if (intensity == Intensity.Mecava)
            wind += WindAmp * 0.8f * MathF.Pow(MathF.Max(0f, MathF.Sin(time * 0.7f)), 6f); // naleti vetra

        // Nove pahulje, srazmerno širini monitora.
        for (int m = 0; m < Monitors.Count; m++)
        {
            var mon = Monitors[m];
            if (mon.Paused) continue;
            float widthDip = mon.Bounds.Width / mon.Scale;
            spawnAcc[m] = MathF.Min(spawnAcc[m] + SpawnPerKDip * widthDip / 1000f * dt, 8f);
            while (spawnAcc[m] >= 1f && Flakes.Count < MaxFlakes)
            {
                spawnAcc[m] -= 1f;
                Spawn(m, wind);
            }
        }

        // Kretanje, sletanje, uklanjanje.
        for (int i = Flakes.Count - 1; i >= 0; i--)
        {
            var f = Flakes[i];
            float prevY = f.Y;

            if (f.Chunk)
            {
                f.Vy = MathF.Min(f.Vy + 700f * f.Scale * dt, 420f * f.Scale);
                f.X += f.Vx * dt;
            }
            else
            {
                f.Phase += f.SwayFreq * dt;
                float vx = (wind * (0.4f + 0.6f * f.Depth) + MathF.Sin(f.Phase) * f.SwayAmp) * f.Scale;
                f.X += vx * dt;
            }
            f.Y += f.Vy * dt;

            bool remove;
            if (TryLand(f, prevY, groundOnly: !f.CanLand))
            {
                remove = true;
            }
            else
            {
                var b = Monitors[f.Monitor].Bounds;
                remove = f.Y - f.R > b.Bottom || f.X < virtLeft - 400 || f.X > virtRight + 400;
            }

            if (remove)
            {
                Flakes[i] = Flakes[^1];
                Flakes.RemoveAt(Flakes.Count - 1);
            }
        }

        UpdateBalls(dt);
        UpdatePlows(dt);
    }

    private void Spawn(int m, float wind)
    {
        var mon = Monitors[m];
        float s = mon.Scale;
        float w = mon.Bounds.Width;
        float d = MathF.Pow(rnd.NextSingle(), 1.3f);
        float vy = (30f + 70f * d + rnd.NextSingle() * 15f) * SpeedMul * s;

        // Pomeri mesto nastanka "uz vetar" da ekran ostane ravnomerno pokriven.
        float fallTime = mon.Bounds.Height / MathF.Max(vy, 1f);
        float shift = Math.Clamp(-wind * s * fallTime * 0.5f, -w * 0.5f, w * 0.5f);
        float margin = w * 0.1f;

        Flakes.Add(new Flake
        {
            X = mon.Bounds.Left - margin + rnd.NextSingle() * (w + 2 * margin) + shift,
            Y = mon.Bounds.Top - (5f + rnd.NextSingle() * 30f) * s,
            Vy = vy,
            R = (1.0f + 2.4f * d) * SizeMul * s,
            Phase = rnd.NextSingle() * MathF.Tau,
            SwayAmp = 6f + rnd.NextSingle() * 18f,
            SwayFreq = 0.6f + rnd.NextSingle() * 1.2f,
            Depth = d,
            Alpha = 0.45f + 0.55f * d,
            Scale = s,
            CanLand = d > 0.3f,
            Monitor = m,
        });
    }

    private bool TryLand(Flake f, float prevY, bool groundOnly)
    {
        Surface? best = null;
        int bestCol = 0;
        float bestY = float.MaxValue;

        foreach (var s in surfaces.Values)
        {
            if (groundOnly && !s.IsGround) continue;
            var r = s.Rect;
            if (f.X < r.Left || f.X >= r.Right || s.Hwnd == f.FromHwnd) continue;
            float chance = s.IsGround ? 1f : f.Chunk ? 0.5f : LandChance;

            int c = (int)((f.X - r.Left) / s.ColPx);
            if ((uint)c >= (uint)s.Cols || !s.Visible[c]) continue;

            float sy = r.Top - s.H[c];
            float bottomPrev = prevY + f.R * 0.5f;
            float bottomNow = f.Y + f.R * 0.5f;
            if (bottomPrev <= sy && bottomNow >= sy && sy < bestY && rnd.NextSingle() < chance)
            {
                best = s; bestCol = c; bestY = sy;
            }
        }

        if (best == null) return false;
        Deposit(best, bestCol, f.R);
        return true;
    }

    private static void Deposit(Surface s, int c, float r)
    {
        float a = r * 1.0f;
        Add(s, c, a * 0.5f);
        Add(s, c - 1, a * 0.25f);
        Add(s, c + 1, a * 0.25f);
        Relax(s, c);
    }

    private static void Add(Surface s, int c, float v)
    {
        if ((uint)c < (uint)s.Cols) s.H[c] += v;
    }

    /// <summary>Sneg se razliva kad je nagib prestrm i tanji je na krajevima prozora.</summary>
    private static void Relax(Surface s, int c)
    {
        int n = s.Cols;
        float maxSlope = s.ColPx * 0.8f;
        int lo = Math.Max(0, c - 6), hi = Math.Min(n - 1, c + 6);

        for (int it = 0; it < 3; it++)
        {
            for (int i = lo; i < hi; i++)
            {
                float d = s.H[i] - s.H[i + 1];
                if (d > maxSlope)
                {
                    float m = (d - maxSlope) * 0.5f;
                    s.H[i] -= m; s.H[i + 1] += m;
                }
                else if (-d > maxSlope)
                {
                    float m = (-d - maxSlope) * 0.5f;
                    s.H[i + 1] -= m; s.H[i] += m;
                }
            }
        }

        for (int i = lo; i <= hi; i++)
        {
            float edge = Math.Min(i, n - 1 - i);
            float cap = s.MaxPx * MathF.Min(1f, (edge + 0.6f) / 4f);
            if (s.H[i] > cap) s.H[i] = cap;
        }
    }
}
