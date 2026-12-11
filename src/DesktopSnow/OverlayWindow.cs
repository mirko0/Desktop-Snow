using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace DesktopSnow;

/// <summary>
/// Providan prozor preko jednog monitora: uvek na vrhu, ne prima klikove,
/// nije u taskbaru ni u Alt+Tab.
/// </summary>
internal sealed class OverlayWindow : Window
{
    private readonly SnowEngine engine;
    private readonly int monitorIndex;
    private readonly SnowView view;
    private IntPtr hwnd;

    public OverlayWindow(SnowEngine engine, int monitorIndex)
    {
        this.engine = engine;
        this.monitorIndex = monitorIndex;

        Title = "Sneg na desktopu";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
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
        long ex = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);
        ex |= Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
        Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, ex);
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
    private static readonly Brush[] FlakeBrushes = CreateFlakeBrushes();
    private static readonly Brush PileFill = Freeze(new SolidColorBrush(Color.FromArgb(248, 250, 252, 255)));
    private static readonly Brush PileEdge = Freeze(new SolidColorBrush(Color.FromArgb(150, 170, 192, 215)));

    private readonly SnowEngine engine;
    private readonly int monitorIndex;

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
                    fc.LineTo(first, false, true);
                    ec.BeginFigure(first, false, false);

                    for (int i = start; i <= end; i++)
                    {
                        var p = new Point(r.Left + (i + 0.5) * s.ColPx, r.Top - s.H[i]);
                        fc.LineTo(p, false, true);
                        ec.LineTo(p, true, true);
                    }

                    var last = new Point(x1, r.Top - s.H[end] * 0.5);
                    fc.LineTo(last, false, true);
                    ec.LineTo(last, true, true);
                    fc.LineTo(new Point(x1, baseY), false, true);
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

    private void DrawFlakes(DrawingContext dc, Native.RECT b)
    {
        var flakes = engine.Flakes;
        for (int i = 0; i < flakes.Count; i++)
        {
            var f = flakes[i];
            float r = f.R * 1.35f; // mekana ivica četke
            if (f.X + r < b.Left || f.X - r > b.Right || f.Y + r < b.Top || f.Y - r > b.Bottom) continue;
            int bucket = Math.Clamp((int)(f.Alpha * AlphaBuckets), 0, AlphaBuckets - 1);
            dc.DrawEllipse(FlakeBrushes[bucket], null, new Point(f.X, f.Y), r, r);
        }
    }

    private static Brush[] CreateFlakeBrushes()
    {
        var arr = new Brush[AlphaBuckets];
        for (int i = 0; i < AlphaBuckets; i++)
        {
            double a = (i + 1.0) / AlphaBuckets;
            var brush = new RadialGradientBrush();
            brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(255 * a), 255, 255, 255), 0.0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(235 * a), 245, 250, 255), 0.55));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 240, 248, 255), 1.0));
            brush.Freeze();
            arr[i] = brush;
        }
        return arr;
    }

    private static Brush Freeze(Brush b)
    {
        b.Freeze();
        return b;
    }
}
