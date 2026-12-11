using System;
using System.Globalization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace DesktopSnow;

/// <summary>
/// Providan prozor preko jednog monitora: uvek na vrhu, ne prima klikove,
/// nije u taskbaru ni u Alt+Tab.
/// </summary>
/// <remarks>
/// Brzi režim (podrazumevan): obična WPF površina koju DWM slaže sa providnošću po pikselu
/// (DwmExtendFrameIntoClientArea), sve ide preko GPU-a.
/// Kompatibilni režim: WPF AllowsTransparency, koji svaku sličicu kopira kroz procesor
/// (sporo na velikim ekranima, ali radi svuda).
/// </remarks>
internal sealed class OverlayWindow : Window
{
    private readonly SnowEngine engine;
    private readonly int monitorIndex;
    private readonly bool compat;
    private readonly SnowView view;
    private IntPtr hwnd;

    public OverlayWindow(SnowEngine engine, int monitorIndex, bool compat)
    {
        this.engine = engine;
        this.monitorIndex = monitorIndex;
        this.compat = compat;

        Title = "Sneg na desktopu";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = compat;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;
        WindowStartupLocation = WindowStartupLocation.Manual;

        var b = Bounds;
        Left = b.Left; Top = b.Top; Width = Math.Max(1, b.Width); Height = Math.Max(1, b.Height);

        view = new SnowView(engine, monitorIndex);
        Content = view;

        SourceInitialized += OnSourceInitialized;
        // Pri prelasku na monitor sa drugim DPI-jem WPF menja veličinu; vraćamo tačne granice.
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(ApplyBounds);
    }

    private Native.RECT Bounds => engine.Monitors[monitorIndex].Bounds;

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        hwnd = new WindowInteropHelper(this).Handle;

        if (!compat)
        {
            // Providna pozadina koju DWM slaže direktno sa GPU površine.
            if (HwndSource.FromHwnd(hwnd) is { CompositionTarget: { } target })
                target.BackgroundColor = Colors.Transparent;
            var margins = new Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            Native.DwmExtendFrameIntoClientArea(hwnd, ref margins);
        }

        long ex = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);
        ex |= Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
        Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, ex);

        // U brzom režimu je layered stil tu samo da bi klikovi prolazili kroz prozor.
        if (!compat)
            Native.SetLayeredWindowAttributes(hwnd, 0, 255, Native.LWA_ALPHA);

        ApplyBounds();
    }

    /// <summary>Postavlja prozor tačno preko monitora, u fizičkim pikselima.</summary>
    public void ApplyBounds()
    {
        if (hwnd == IntPtr.Zero) return;
        var b = Bounds;
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, b.Left, b.Top, b.Width, b.Height,
            Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
    }

    /// <summary>Vraća prozor na vrh ako ga je neki drugi "uvek na vrhu" prozor prekrio.</summary>
    public void Raise()
    {
        if (hwnd == IntPtr.Zero) return;
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
    }

    public void Redraw() => view.InvalidateVisual();
}

/// <summary>Crta pahulje i nagomilani sneg za jedan monitor.</summary>
internal sealed class SnowView : FrameworkElement
{
    private const int AlphaBuckets = 6;
    private const int FlakeSides = 8;
    private static readonly Brush[] FlakeBrushes = CreateFlakeBrushes();
    private static readonly Brush PileFill = Freeze(new SolidColorBrush(Color.FromArgb(248, 250, 252, 255)));
    private static readonly Brush PileEdge = Freeze(new SolidColorBrush(Color.FromArgb(150, 170, 192, 215)));
    private static readonly Brush StatsBack = Freeze(new SolidColorBrush(Color.FromArgb(170, 10, 25, 45)));
    private static readonly Typeface StatsFont = new("Segoe UI");
    private static readonly double[] Cos = new double[FlakeSides];
    private static readonly double[] Sin = new double[FlakeSides];

    private readonly SnowEngine engine;
    private readonly int monitorIndex;
    private readonly StreamGeometry?[] flakeGeo = new StreamGeometry?[AlphaBuckets];
    private readonly StreamGeometryContext?[] flakeCtx = new StreamGeometryContext?[AlphaBuckets];
    private readonly Point[] poly = new Point[FlakeSides - 1];
    private string? statsCacheText;
    private FormattedText? statsCache;

    static SnowView()
    {
        for (int i = 0; i < FlakeSides; i++)
        {
            double a = i * 2 * Math.PI / FlakeSides;
            Cos[i] = Math.Cos(a);
            Sin[i] = Math.Sin(a);
        }
    }

    public SnowView(SnowEngine engine, int monitorIndex)
    {
        this.engine = engine;
        this.monitorIndex = monitorIndex;
        IsHitTestVisible = false;
        Focusable = false;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (monitorIndex >= engine.Monitors.Count || ActualWidth <= 0 || ActualHeight <= 0) return;
        var mon = engine.Monitors[monitorIndex];
        var b = mon.Bounds;

        // Sve crtamo u fizičkim pikselima ekrana; transformacija ih prevodi u ovaj prozor.
        double sx = b.Width / ActualWidth, sy = b.Height / ActualHeight;
        dc.PushTransform(new MatrixTransform(1 / sx, 0, 0, 1 / sy, -b.Left / sx, -b.Top / sy));

        DrawPiles(dc, b, mon.Scale);
        DrawFlakes(dc, b);

        dc.Pop();

        if (engine.StatsText is { } stats && b.Contains(0, 0))
            DrawStats(dc, stats);
    }

    private void DrawPiles(DrawingContext dc, Native.RECT b, float scale)
    {
        var fill = new StreamGeometry();
        var edge = new StreamGeometry();
        bool any = false;

        using (var fc = fill.Open())
        using (var ec = edge.Open())
        {
            foreach (var s in engine.Surfaces)
            {
                var r = s.Rect;
                if (r.Right < b.Left || r.Left > b.Right || r.Top < b.Top || r.Top > b.Bottom) continue;

                double baseY = r.Top + s.Scale; // malo preko ivice prozora, bez procepa
                int n = s.Cols, c = 0;
                while (c < n)
                {
                    if (!s.Visible[c] || s.H[c] < 0.3f) { c++; continue; }
                    int start = c;
                    while (c < n && s.Visible[c] && s.H[c] >= 0.3f) c++;
                    int end = c - 1;

                    double x0 = r.Left + start * s.ColPx;
                    double x1 = Math.Min(r.Right, r.Left + (end + 1) * s.ColPx);
                    var first = new Point(x0, r.Top - s.H[start] * 0.5);

                    fc.BeginFigure(new Point(x0, baseY), true, true);
                    fc.LineTo(first, false, false);
                    ec.BeginFigure(first, false, false);

                    for (int i = start; i <= end; i++)
                    {
                        var p = new Point(r.Left + (i + 0.5) * s.ColPx, r.Top - s.H[i]);
                        fc.LineTo(p, false, false);
                        ec.LineTo(p, true, true);
                    }

                    var last = new Point(x1, r.Top - s.H[end] * 0.5);
                    fc.LineTo(last, false, false);
                    ec.LineTo(last, true, true);
                    fc.LineTo(new Point(x1, baseY), false, false);
                    any = true;
                }
            }
        }

        if (!any) return;
        fill.Freeze();
        edge.Freeze();
        var pen = new Pen(PileEdge, scale) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        dc.DrawGeometry(PileFill, null, fill);
        dc.DrawGeometry(null, pen, edge);
    }

    /// <summary>
    /// Sve pahulje iste providnosti idu u jednu geometriju (osmougao po pahulji),
    /// pa je cela sličica svega nekoliko poziva crtanja umesto stotina.
    /// </summary>
    private void DrawFlakes(DrawingContext dc, Native.RECT b)
    {
        var flakes = engine.Flakes;
        for (int i = 0; i < flakes.Count; i++)
        {
            var f = flakes[i];
            float r = f.R;
            if (f.X + r < b.Left || f.X - r > b.Right || f.Y + r < b.Top || f.Y - r > b.Bottom) continue;

            int bucket = Math.Clamp((int)(f.Alpha * AlphaBuckets), 0, AlphaBuckets - 1);
            var ctx = flakeCtx[bucket];
            if (ctx == null)
            {
                var g = new StreamGeometry { FillRule = FillRule.Nonzero };
                flakeGeo[bucket] = g;
                ctx = flakeCtx[bucket] = g.Open();
            }

            ctx.BeginFigure(new Point(f.X + r * Cos[0], f.Y + r * Sin[0]), true, true);
            for (int k = 1; k < FlakeSides; k++)
                poly[k - 1] = new Point(f.X + r * Cos[k], f.Y + r * Sin[k]);
            ctx.PolyLineTo(poly, false, false);
        }

        for (int i = 0; i < AlphaBuckets; i++)
        {
            if (flakeCtx[i] is not { } ctx) continue;
            ctx.Close();
            var g = flakeGeo[i]!;
            g.Freeze();
            dc.DrawGeometry(FlakeBrushes[i], null, g);
            flakeCtx[i] = null;
            flakeGeo[i] = null;
        }
    }

    private void DrawStats(DrawingContext dc, string text)
    {
        if (statsCache == null || statsCacheText != text)
        {
            statsCacheText = text;
            statsCache = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                StatsFont, 13, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }
        dc.DrawRoundedRectangle(StatsBack, null, new Rect(8, 8, statsCache.Width + 16, statsCache.Height + 10), 4, 4);
        dc.DrawText(statsCache, new Point(16, 13));
    }

    private static Brush[] CreateFlakeBrushes()
    {
        var arr = new Brush[AlphaBuckets];
        for (int i = 0; i < AlphaBuckets; i++)
        {
            double a = 0.35 + 0.65 * (i + 1.0) / AlphaBuckets;
            arr[i] = Freeze(new SolidColorBrush(Color.FromArgb((byte)(255 * a), 255, 255, 255)));
        }
        return arr;
    }

    private static Brush Freeze(Brush b)
    {
        b.Freeze();
        return b;
    }
}
