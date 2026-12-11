using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Threading;

namespace DesktopSnow;

/// <summary>Povezuje animaciju, prozore preko monitora i tray ikonicu.</summary>
internal sealed class SnowController : IDisposable
{
    // ~30 sličica u sekundi: dovoljno glatko, a štedi procesor.
    private const int FrameIntervalMs = 30;

    private readonly Settings settings;
    private readonly SnowEngine engine = new();
    private readonly List<OverlayWindow> overlays = new();
    private readonly DispatcherTimer timer;
    private readonly Stopwatch clock = new();
    private TrayIcon? tray;
    private double lastT, scanAcc, monitorAcc, raiseAcc;
    private bool disposed;

    public SnowController(Settings settings)
    {
        this.settings = settings;
        engine.Intensity = settings.Intensity;
        timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(FrameIntervalMs)
        };
        timer.Tick += OnTick;
    }

    public Settings Settings => settings;

    public void Start()
    {
        tray = new TrayIcon(this);
        tray.Refresh();
        BuildOverlays();
        if (settings.Enabled) Resume();
    }

    private void BuildOverlays()
    {
        CloseOverlays();

        engine.SetMonitors(Native.GetMonitors());
        for (int i = 0; i < engine.Monitors.Count; i++)
            overlays.Add(new OverlayWindow(engine, i));
    }

    private void Resume()
    {
        engine.Rescan();
        foreach (var o in overlays)
        {
            o.Show();
            o.ApplyBounds();
        }
        clock.Restart();
        lastT = 0;
        timer.Start();
    }

    private void Pause()
    {
        timer.Stop();
        foreach (var o in overlays) o.Hide();
        engine.Clear();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        double now = clock.Elapsed.TotalSeconds;
        float dt = (float)Math.Min(0.1, now - lastT);
        lastT = now;

        // Promena monitora (priključen/isključen, promenjena rezolucija ili skaliranje).
        monitorAcc += dt;
        if (monitorAcc >= 2.0)
        {
            monitorAcc = 0;
            var mons = Native.GetMonitors();
            if (!engine.SameMonitors(mons))
            {
                BuildOverlays();
                Resume();
                return;
            }
        }

        scanAcc += dt;
        if (scanAcc >= 0.1)
        {
            scanAcc = 0;
            engine.Rescan();
        }

        raiseAcc += dt;
        if (raiseAcc >= 2.0)
        {
            raiseAcc = 0;
            foreach (var o in overlays) o.Raise();
        }

        engine.Update(dt);

        for (int i = 0; i < overlays.Count && i < engine.Monitors.Count; i++)
        {
            var o = overlays[i];
            if (engine.Monitors[i].Paused)
            {
                if (o.IsVisible) o.Hide();
                continue;
            }
            if (!o.IsVisible)
            {
                o.Show();
                o.ApplyBounds();
            }
            o.Redraw();
        }
    }

    private void CloseOverlays()
    {
        foreach (var o in overlays)
        {
            try { o.Close(); }
            catch (InvalidOperationException) { /* već zatvoren pri gašenju aplikacije */ }
        }
        overlays.Clear();
    }

    // ---- Akcije iz tray menija -----------------------------------------------------------

    public void ToggleEnabled() => SetEnabled(!settings.Enabled);

    public void SetEnabled(bool enabled)
    {
        if (settings.Enabled == enabled) return;
        settings.Enabled = enabled;
        settings.Save();
        if (enabled) Resume(); else Pause();
        tray?.Refresh();
    }

    public void SetIntensity(Intensity value)
    {
        settings.Intensity = value;
        engine.Intensity = value;
        settings.Save();
        tray?.Refresh();
    }

    public void ShakeOff() => engine.ShakeOff();

    public void Exit()
    {
        Dispose();
        System.Windows.Application.Current.Shutdown();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Stop();
        CloseOverlays();
        tray?.Dispose();
        tray = null;
        settings.Save();
    }
}
