using System;
using System.Globalization;
using System.Runtime.InteropServices;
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

    private const long ClickThroughStyles =
        Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;

    private bool interactive;
    private bool probing;

    public IntPtr Handle => hwnd;

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        hwnd = new WindowInteropHelper(this).Handle;
        var source = HwndSource.FromHwnd(hwnd);
        source?.AddHook(WndProc);

        if (!compat)
        {
            // Providna pozadina koju DWM slaže direktno sa GPU površine.
            if (source is { CompositionTarget: { } target })
                target.BackgroundColor = Colors.Transparent;
            var margins = new Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            Native.DwmExtendFrameIntoClientArea(hwnd, ref margins);
        }

        EnsureClickThrough();
        ApplyBounds();
    }

    /// <summary>
    /// Ponovo postavlja stilove zbog kojih klikovi prolaze kroz prozor (WPF ume da ih prepiše).
    /// </summary>
    public void EnsureClickThrough()
    {
        if (hwnd == IntPtr.Zero) return;
        long ex = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);
        long want = ex | ClickThroughStyles;
        if (interactive) want &= ~Native.WS_EX_TRANSPARENT;
        if (want != ex) Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, want);

        // U brzom režimu je layered stil tu samo da bi klikovi prolazili kroz prozor.
        if (!compat)
            Native.SetLayeredWindowAttributes(hwnd, 0, 255, Native.LWA_ALPHA);
    }

    /// <summary>
    /// Proverava da li ovaj prozor hvata miš tamo gde ne bi smeo (van režima igre).
    /// Windows za prozor kroz koji klikovi prolaze ne vraća njega iz WindowFromPoint.
    /// </summary>
    public bool BlocksInput()
    {
        if (hwnd == IntPtr.Zero || interactive || !IsVisible) return false;
        var b = Bounds;
        // Za vreme provere isključujemo rezervni odgovor na WM_NCHITTEST, da bi se videlo
        // da li sami stilovi propuštaju klikove (drugi programi ne vide taj odgovor).
        probing = true;
        try
        {
            for (int i = 1; i <= 3; i++)
            {
                var pt = new Native.POINT { X = b.Left + b.Width * i / 4, Y = b.Top + b.Height * i / 4 };
                var hit = Native.WindowFromPoint(pt);
                if (hit != IntPtr.Zero && Native.GetAncestor(hit, Native.GA_ROOT) == hwnd) return true;
            }
            return false;
        }
        finally
        {
            probing = false;
        }
    }

    private IntPtr WndProc(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case Native.WM_NCHITTEST when !interactive && !probing:
                // Rezerva: miš nikad ne "pogađa" ovaj prozor van režima igre.
                handled = true;
                return new IntPtr(Native.HTTRANSPARENT);

            case Native.WM_STYLECHANGING when (int)wParam == Native.GWL_EXSTYLE:
                // Ne damo nikome (ni samom WPF-u) da skine stilove za prolaz klikova.
                var ss = Marshal.PtrToStructure<Native.STYLESTRUCT>(lParam);
                uint want = ss.StyleNew | (uint)ClickThroughStyles;
                if (interactive) want &= ~(uint)Native.WS_EX_TRANSPARENT;
                if (want != ss.StyleNew)
                {
                    ss.StyleNew = want;
                    Marshal.StructureToPtr(ss, lParam, false);
                }
                break;
        }
        return IntPtr.Zero;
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

    /// <summary>U režimu igre prozor prima miš (klikovi više ne prolaze do prozora ispod).</summary>
    public void SetInteractive(bool on)
    {
        interactive = on;
        EnsureClickThrough();
        IsHitTestVisible = on;
        view.IsHitTestVisible = on;
        Cursor = on ? System.Windows.Input.Cursors.Hand : null;
    }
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
    private static readonly Brush GameTint = Freeze(new SolidColorBrush(Color.FromArgb(22, 120, 170, 255)));
    private static readonly Brush BallFill = Freeze(new RadialGradientBrush(
        new GradientStopCollection
        {
            new GradientStop(Color.FromRgb(255, 255, 255), 0.0),
            new GradientStop(Color.FromRgb(240, 246, 252), 0.6),
            new GradientStop(Color.FromRgb(200, 214, 230), 1.0),
        })
    { GradientOrigin = new Point(0.35, 0.3), Center = new Point(0.42, 0.38), RadiusX = 0.65, RadiusY = 0.65 });
    private static readonly Brush BallEdge = Freeze(new SolidColorBrush(Color.FromArgb(160, 150, 172, 196)));
    private static readonly Brush BallSpeck = Freeze(new SolidColorBrush(Color.FromArgb(70, 120, 140, 165)));
    private static readonly Brush Coal = Freeze(new SolidColorBrush(Color.FromRgb(30, 30, 34)));
    private static readonly Brush Carrot = Freeze(new SolidColorBrush(Color.FromRgb(240, 120, 30)));
    private static readonly Brush Stick = Freeze(new SolidColorBrush(Color.FromRgb(110, 70, 40)));
    private static readonly Brush Scarf = Freeze(new SolidColorBrush(Color.FromRgb(200, 40, 50)));
    private static readonly Brush HatBand = Freeze(new SolidColorBrush(Color.FromRgb(180, 30, 40)));
    private static readonly Brush TruckBody = Freeze(new SolidColorBrush(Color.FromRgb(242, 168, 28)));
    private static readonly Brush TruckCab = Freeze(new SolidColorBrush(Color.FromRgb(226, 120, 20)));
    private static readonly Brush TruckGlass = Freeze(new SolidColorBrush(Color.FromRgb(170, 210, 240)));
    private static readonly Brush TruckDark = Freeze(new SolidColorBrush(Color.FromRgb(45, 48, 55)));
    private static readonly Brush TruckBlade = Freeze(new SolidColorBrush(Color.FromRgb(200, 205, 212)));
    private static readonly Brush TruckStripe = Freeze(new SolidColorBrush(Color.FromRgb(30, 30, 34)));
    private static readonly Brush HubCap = Freeze(new SolidColorBrush(Color.FromRgb(170, 175, 185)));
    private static readonly Brush BeaconOn = Freeze(new SolidColorBrush(Color.FromRgb(255, 140, 0)));
    private static readonly Brush BeaconGlow = Freeze(new SolidColorBrush(Color.FromArgb(90, 255, 160, 40)));
    private static readonly Brush BeaconOff = Freeze(new SolidColorBrush(Color.FromRgb(150, 80, 20)));
    private const string GameHint = "Igra sa snegom:  levi klik i vuci = grudva (kotrljaj je po snegu da raste)  ·  pusti = baci  ·  "
        + "tri grudve jedna na drugu = sneško  ·  desni klik = lopata  ·  Esc = kraj";
    private FormattedText? hintCache;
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

        if (engine.GameMode)
            dc.DrawRectangle(GameTint, null, new Rect(b.Left, b.Top, b.Width, b.Height));

        DrawPiles(dc, b, mon.Scale);
        DrawBalls(dc, b);
        DrawPlows(dc, b);
        DrawFlakes(dc, b);

        dc.Pop();

        if (engine.GameMode)
            DrawHint(dc);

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

    private void DrawBalls(DrawingContext dc, Native.RECT bounds)
    {
        var balls = engine.Balls;
        // Prvo donje grudve, pa gornje, da glava bude preko tela.
        for (int pass = 0; pass < 3; pass++)
        {
            foreach (var ball in balls)
            {
                int level = ball.Below == null ? 0 : ball.Below.Below == null ? 1 : 2;
                if (level != pass) continue;
                if (ball.X + ball.R * 2 < bounds.Left || ball.X - ball.R * 2 > bounds.Right ||
                    ball.Y + ball.R < bounds.Top || ball.Y - ball.R * 3 > bounds.Bottom) continue;
                DrawBall(dc, ball);
            }
        }
    }

    private void DrawPlows(DrawingContext dc, Native.RECT bounds)
    {
        foreach (var p in engine.Plows)
        {
            if (p.X < bounds.Left - 40 * p.Scale || p.X > bounds.Right + 40 * p.Scale ||
                p.Y < bounds.Top || p.Y - 25 * p.Scale > bounds.Bottom) continue;
            if (p.State == PlowState.Driving && p.On is { } surf)
            {
                int col = (int)((p.X - surf.Rect.Left) / surf.ColPx);
                // Ako je baš to mesto prekriveno drugim prozorom, ne crtamo kamion preko njega.
                if (col >= 0 && col < surf.Cols && !surf.Visible[col]) continue;
            }
            DrawPlow(dc, p);
        }
    }

    /// <summary>Mali narandžasti kamion sa raonikom i rotacionim svetlom. Jedinica u = 1 DIP.</summary>
    private static void DrawPlow(DrawingContext dc, Plow p)
    {
        double u = p.Scale, d = p.Dir, x0 = p.X, y0 = p.Y;
        // Pomoćne funkcije: x u "kamion" koordinatama (napred je +), y nagore je -.
        Rect R(double xa, double xb, double ya, double yb)
        {
            double a = x0 + d * xa * u, b = x0 + d * xb * u;
            return new Rect(Math.Min(a, b), y0 + ya * u, Math.Abs(b - a), (yb - ya) * u);
        }
        Point P(double x, double y) => new(x0 + d * x * u, y0 + y * u);

        double bounce = p.State == PlowState.Driving ? Math.Sin(p.Time * 18) * 0.35 : 0;
        dc.PushTransform(new TranslateTransform(0, bounce * u));

        // Šasija, sanduk, kabina.
        dc.DrawRectangle(TruckDark, null, R(-18, 13, -6.5, -3));
        dc.DrawRoundedRectangle(TruckBody, null, R(-18, 1.5, -14, -5.5), 1.2 * u, 1.2 * u);
        dc.DrawRectangle(TruckStripe, null, R(-18, 1.5, -8.5, -7.3));
        dc.DrawRoundedRectangle(TruckCab, null, R(2, 13, -17, -5.5), 2 * u, 2 * u);
        dc.DrawRoundedRectangle(TruckGlass, null, R(6.5, 11.8, -15.3, -10.5), 1 * u, 1 * u);

        // Raonik ispred kabine: zakošena ploča.
        var blade = new StreamGeometry();
        using (var g = blade.Open())
        {
            g.BeginFigure(P(13.5, -9.5), true, true);
            g.LineTo(P(16, -10.5), true, false);
            g.LineTo(P(19.5, 0.3), true, false);
            g.LineTo(P(13.5, 0.3), true, false);
        }
        blade.Freeze();
        dc.DrawGeometry(TruckBlade, new Pen(TruckDark, 0.8 * u), blade);

        // Rotaciono svetlo.
        bool on = Math.Sin(p.Time * 10) > 0;
        var beacon = P(7.5, -18.8);
        if (on) dc.DrawEllipse(BeaconGlow, null, beacon, 4.2 * u, 4.2 * u);
        dc.DrawEllipse(on ? BeaconOn : BeaconOff, null, beacon, 1.8 * u, 1.8 * u);

        dc.Pop();

        // Točkovi (bez poskakivanja), sa krakom koji se okreće.
        double spin = p.X / (3.5 * u);
        foreach (double wx in new[] { -11.0, 7.5 })
        {
            var c = P(wx, -3.3);
            dc.DrawEllipse(TruckDark, null, c, 3.5 * u, 3.5 * u);
            dc.DrawEllipse(HubCap, null, c, 1.4 * u, 1.4 * u);
            var spoke = new Point(c.X + Math.Cos(spin) * 2.6 * u, c.Y + Math.Sin(spin) * 2.6 * u);
            dc.DrawEllipse(HubCap, null, spoke, 0.6 * u, 0.6 * u);
        }
    }

    private void DrawBall(DrawingContext dc, Snowball ball)
    {
        double x = ball.X, y = ball.Y, r = ball.R;
        var c = new Point(x, y);
        bool head = SnowEngine.IsSnowmanHead(ball);
        bool body = !head && SnowEngine.IsSnowmanBody(ball, engine.Balls);

        if (body) DrawArms(dc, x, y, r);

        var edge = new Pen(BallEdge, Math.Max(1.0, ball.Scale));
        dc.DrawEllipse(BallFill, edge, c, r, r);

        // Tačkice koje se okreću pokazuju da se grudva kotrlja.
        for (int k = 0; k < 3; k++)
        {
            double a = ball.Angle + k * 2.1;
            double d = r * (0.35 + 0.18 * k);
            dc.DrawEllipse(BallSpeck, null, new Point(x + Math.Cos(a) * d, y + Math.Sin(a) * d), r * 0.07, r * 0.07);
        }

        if (body)
        {
            for (int k = -1; k <= 1; k++)
                dc.DrawEllipse(Coal, null, new Point(x, y + k * r * 0.38), r * 0.09, r * 0.09);
        }

        if (head) DrawFace(dc, x, y, r);
    }

    private static void DrawArms(DrawingContext dc, double x, double y, double r)
    {
        var pen = new Pen(Stick, Math.Max(1.5, r * 0.08)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        foreach (int side in new[] { -1, 1 })
        {
            var from = new Point(x + side * r * 0.75, y - r * 0.1);
            var to = new Point(x + side * r * 1.75, y - r * 0.75);
            dc.DrawLine(pen, from, to);
            var mid = new Point(x + side * r * 1.5, y - r * 0.58);
            dc.DrawLine(pen, mid, new Point(mid.X + side * r * 0.25, mid.Y + r * 0.05));
            dc.DrawLine(pen, to, new Point(to.X + side * r * 0.12, to.Y - r * 0.2));
        }
    }

    private static void DrawFace(DrawingContext dc, double x, double y, double r)
    {
        // Šal oko vrata.
        dc.DrawRoundedRectangle(Scarf, null, new Rect(x - r * 0.85, y + r * 0.72, r * 1.7, r * 0.24), r * 0.1, r * 0.1);
        dc.DrawRoundedRectangle(Scarf, null, new Rect(x + r * 0.35, y + r * 0.8, r * 0.22, r * 0.75), r * 0.08, r * 0.08);

        // Oči i osmeh od uglja.
        dc.DrawEllipse(Coal, null, new Point(x - r * 0.3, y - r * 0.22), r * 0.1, r * 0.1);
        dc.DrawEllipse(Coal, null, new Point(x + r * 0.3, y - r * 0.22), r * 0.1, r * 0.1);
        for (int k = -2; k <= 2; k++)
        {
            double a = Math.PI / 2 + k * 0.32;
            dc.DrawEllipse(Coal, null, new Point(x + Math.Cos(a) * r * 0.48, y + Math.Sin(a) * r * 0.48 - r * 0.05), r * 0.055, r * 0.055);
        }

        // Nos od šargarepe.
        var nose = new StreamGeometry();
        using (var ctx = nose.Open())
        {
            ctx.BeginFigure(new Point(x, y - r * 0.08), true, true);
            ctx.LineTo(new Point(x + r * 0.7, y + r * 0.04), false, false);
            ctx.LineTo(new Point(x, y + r * 0.12), false, false);
        }
        nose.Freeze();
        dc.DrawGeometry(Carrot, null, nose);

        // Šešir.
        dc.DrawRectangle(Coal, null, new Rect(x - r * 0.8, y - r * 0.92, r * 1.6, r * 0.14));
        dc.DrawRectangle(Coal, null, new Rect(x - r * 0.5, y - r * 1.65, r * 1.0, r * 0.76));
        dc.DrawRectangle(HatBand, null, new Rect(x - r * 0.5, y - r * 1.05, r * 1.0, r * 0.14));
    }

    private void DrawHint(DrawingContext dc)
    {
        hintCache ??= new FormattedText(GameHint, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            StatsFont, 13, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        { MaxTextWidth = Math.Max(200, ActualWidth - 60) };
        double w = hintCache.Width, h = hintCache.Height;
        double x = (ActualWidth - w) / 2;
        dc.DrawRoundedRectangle(StatsBack, null, new Rect(x - 12, 40, w + 24, h + 12), 6, 6);
        dc.DrawText(hintCache, new Point(x, 46));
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
