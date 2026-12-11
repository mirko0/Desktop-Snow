using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Interop;
using System.Windows.Threading;

namespace DesktopSnow;

/// <summary>Povezuje animaciju, prozore preko monitora, prečice i tray ikonicu.</summary>
internal sealed class SnowController : IDisposable
{
    // ~30 sličica u sekundi: dovoljno glatko, a štedi procesor.
    private const int FrameIntervalMs = 30;
    private const double ScanInterval = 0.15;

    private const int HotkeyToggle = 1; // Ctrl+Alt+S
    private const int HotkeyGame = 2;   // Ctrl+Alt+G
    private const int VK_LBUTTON = 0x01, VK_RBUTTON = 0x02, VK_ESCAPE = 0x1B;

    private readonly Settings settings;
    private readonly SnowEngine engine = new();
    private readonly List<OverlayWindow> overlays = new();
    private readonly DispatcherTimer timer;
    private readonly Stopwatch clock = new();
    private readonly Process process = Process.GetCurrentProcess();
    private TrayIcon? tray;
    private double lastT, scanAcc, monitorAcc, raiseAcc;
    private bool hotkeysRegistered, gameHotkeyRegistered;
    private bool disposed;

    // Merenje za prikaz FPS/CPU.
    private double statsAcc;
    private int statsFrames;
    private TimeSpan statsCpu;

    public SnowController(Settings settings)
    {
        this.settings = settings;
        engine.Intensity = settings.Intensity;
        engine.PlowsEnabled = settings.Plows;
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
        RegisterHotkeys();
        BuildOverlays();
        if (settings.Enabled) Resume();
    }

    // ---- Globalne prečice ---------------------------------------------------------------

    private void RegisterHotkeys()
    {
        // Bez prozora: WM_HOTKEY stiže u red poruka niti i hvatamo ga kroz ComponentDispatcher.
        hotkeysRegistered = Native.RegisterHotKey(IntPtr.Zero, HotkeyToggle,
            Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, 0x53 /* S */);
        gameHotkeyRegistered = Native.RegisterHotKey(IntPtr.Zero, HotkeyGame,
            Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, 0x47 /* G */);
        ComponentDispatcher.ThreadFilterMessage += OnThreadMessage;
    }

    private void OnThreadMessage(ref MSG msg, ref bool handled)
    {
        if (msg.message != Native.WM_HOTKEY) return;
        switch ((int)msg.wParam)
        {
            case HotkeyToggle:
                ToggleEnabled();
                handled = true;
                break;
            case HotkeyGame:
                ToggleGameMode();
                handled = true;
                break;
        }
    }

    // ---- Prozori preko monitora ---------------------------------------------------------

    private void BuildOverlays()
    {
        CloseOverlays();
        engine.SetMonitors(Native.GetMonitors());
        for (int i = 0; i < engine.Monitors.Count; i++)
            overlays.Add(new OverlayWindow(engine, i, !settings.FastRender));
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
        raiseAcc = 1.6; // prva provera klikova odmah posle pokretanja
        ResetStats();
        timer.Start();
    }

    private void Pause()
    {
        SetGameMode(false);
        timer.Stop();
        foreach (var o in overlays) o.Hide();
        engine.Clear();
    }

    // ---- Glavna petlja ------------------------------------------------------------------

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
                SetGameMode(false);
                BuildOverlays();
                Resume();
                return;
            }
        }

        scanAcc += dt;
        if (scanAcc >= ScanInterval)
        {
            scanAcc = 0;
            engine.Rescan();
        }

        raiseAcc += dt;
        if (raiseAcc >= 2.0)
        {
            raiseAcc = 0;
            foreach (var o in overlays) o.Raise();
            if (CheckClickThrough()) return;
        }

        if (engine.GameMode) PollGameInput(dt);
        engine.Update(dt);
        UpdateStats(dt);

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

    /// <summary>
    /// Bezbednosna provera: ako sneg ipak hvata klikove (a nije režim igre), prvo vrati stilove,
    /// pa pređi na kompatibilni režim, a ako ni to ne pomogne, ugasi sneg.
    /// Vraća true ako su prozori ponovo napravljeni.
    /// </summary>
    private bool CheckClickThrough()
    {
        if (engine.GameMode) return false;
        bool blocking = false;
        foreach (var o in overlays)
        {
            o.EnsureClickThrough();
            if (o.BlocksInput()) blocking = true;
        }
        if (!blocking) return false;

        if (settings.FastRender)
        {
            SetFastRender(false);
            tray?.Notify("Brzi režim crtanja je blokirao klikove, pa sam prešao na kompatibilni.");
        }
        else
        {
            SetEnabled(false);
            tray?.Notify("Sneg je blokirao klikove, pa sam ga ugasio. Uključiš ga iz menija ili sa Ctrl+Alt+S.");
        }
        return true;
    }

    private static bool KeyDown(int vk) => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;

    private void PollGameInput(float dt)
    {
        if (KeyDown(VK_ESCAPE))
        {
            SetGameMode(false);
            return;
        }
        if (!Native.GetCursorPos(out var p)) return;
        engine.GameInput(p.X, p.Y, KeyDown(VK_LBUTTON), KeyDown(VK_RBUTTON), dt);
    }

    private void SetGameMode(bool on)
    {
        if (engine.GameMode == on) return;
        engine.SetGameMode(on);
        foreach (var o in overlays) o.SetInteractive(on);
        tray?.Refresh();
    }

    private void ResetStats()
    {
        statsAcc = 0;
        statsFrames = 0;
        process.Refresh();
        statsCpu = process.TotalProcessorTime;
        if (!settings.ShowStats) engine.StatsText = null;
    }

    private void UpdateStats(float dt)
    {
        if (!settings.ShowStats) return;
        statsAcc += dt;
        statsFrames++;
        if (statsAcc < 1.0) return;

        process.Refresh();
        var cpu = process.TotalProcessorTime;
        double cpuPct = (cpu - statsCpu).TotalSeconds / statsAcc / Environment.ProcessorCount * 100.0;
        double fps = statsFrames / statsAcc;
        string mode = settings.FastRender ? "brzi (probno)" : "kompatibilni";
        engine.StatsText = $"{fps:0} FPS  ·  CPU {cpuPct:0.0}%  ·  {engine.Flakes.Count} pahulja  ·  crtanje: {mode}";

        statsCpu = cpu;
        statsAcc = 0;
        statsFrames = 0;
    }

    // ---- Akcije iz tray menija ----------------------------------------------------------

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

    public void SendPlows()
    {
        if (!settings.Enabled) SetEnabled(true);
        engine.SendPlows();
    }

    public void TogglePlows()
    {
        settings.Plows = !settings.Plows;
        engine.PlowsEnabled = settings.Plows;
        settings.Save();
        tray?.Refresh();
    }

    public bool GameMode => engine.GameMode;

    public void ToggleGameMode()
    {
        if (!settings.Enabled) SetEnabled(true);
        SetGameMode(!engine.GameMode);
    }

    public void ToggleStats()
    {
        settings.ShowStats = !settings.ShowStats;
        settings.Save();
        ResetStats();
        tray?.Refresh();
    }

    public void ToggleFastRender() => SetFastRender(!settings.FastRender);

    private void SetFastRender(bool on)
    {
        settings.FastRender = on;
        settings.Save();
        SetGameMode(false);
        timer.Stop();
        BuildOverlays();
        if (settings.Enabled) Resume();
        tray?.Refresh();
    }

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
        ComponentDispatcher.ThreadFilterMessage -= OnThreadMessage;
        if (hotkeysRegistered) Native.UnregisterHotKey(IntPtr.Zero, HotkeyToggle);
        if (gameHotkeyRegistered) Native.UnregisterHotKey(IntPtr.Zero, HotkeyGame);
        CloseOverlays();
        tray?.Dispose();
        tray = null;
        settings.Save();
    }
}
