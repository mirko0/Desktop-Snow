using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DesktopSnow;

/// <summary>Ikonica u system trayu sa menijem na srpskom.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly SnowController controller;
    private readonly NotifyIcon icon;
    private readonly ToolStripMenuItem enabledItem;
    private readonly ToolStripMenuItem slaboItem, srednjeItem, mecavaItem;
    private readonly ToolStripMenuItem statsItem, compatItem, gameItem, plowsItem;
    private readonly Icon iconImage;

    public TrayIcon(SnowController controller)
    {
        this.controller = controller;

        enabledItem = new ToolStripMenuItem("Sneg uključen", null, (_, _) => controller.ToggleEnabled())
        {
            ShortcutKeyDisplayString = "Ctrl+Alt+S",
        };

        slaboItem = new ToolStripMenuItem("Slabo", null, (_, _) => controller.SetIntensity(Intensity.Slabo));
        srednjeItem = new ToolStripMenuItem("Srednje", null, (_, _) => controller.SetIntensity(Intensity.Srednje));
        mecavaItem = new ToolStripMenuItem("Mećava", null, (_, _) => controller.SetIntensity(Intensity.Mecava));
        var intensityMenu = new ToolStripMenuItem("Jačina snega");
        intensityMenu.DropDownItems.AddRange(new ToolStripItem[] { slaboItem, srednjeItem, mecavaItem });

        gameItem = new ToolStripMenuItem("Igraj se sa snegom", null, (_, _) => controller.ToggleGameMode())
        {
            ShortcutKeyDisplayString = "Ctrl+Alt+G",
        };
        var shakeItem = new ToolStripMenuItem("Otresi sneg sa prozora", null, (_, _) => controller.ShakeOff());
        plowsItem = new ToolStripMenuItem("Čistači snega sami dolaze", null, (_, _) => controller.TogglePlows());
        var sendPlowsItem = new ToolStripMenuItem("Pošalji čistače odmah", null, (_, _) => controller.SendPlows());
        var plowMenu = new ToolStripMenuItem("Čistači snega");
        plowMenu.DropDownItems.AddRange(new ToolStripItem[] { plowsItem, sendPlowsItem });

        statsItem = new ToolStripMenuItem("Prikaži FPS i CPU", null, (_, _) => controller.ToggleStats());
        compatItem = new ToolStripMenuItem("Brzi režim crtanja (probno)", null, (_, _) => controller.ToggleFastRender());
        var advancedMenu = new ToolStripMenuItem("Napredno");
        advancedMenu.DropDownItems.AddRange(new ToolStripItem[] { statsItem, compatItem });
        var exitItem = new ToolStripMenuItem("Izlaz", null, (_, _) => controller.Exit());

        var menu = new ContextMenuStrip();
        menu.Items.AddRange(new ToolStripItem[]
        {
            enabledItem,
            intensityMenu,
            gameItem,
            shakeItem,
            plowMenu,
            advancedMenu,
            new ToolStripSeparator(),
            exitItem,
        });

        iconImage = CreateSnowflakeIcon();
        icon = new NotifyIcon
        {
            Icon = iconImage,
            Text = "Sneg na desktopu",
            ContextMenuStrip = menu,
            Visible = true,
        };
        // Dupli klik uključuje/isključuje sneg.
        icon.DoubleClick += (_, _) => controller.ToggleEnabled();
    }

    public void Refresh()
    {
        var s = controller.Settings;
        enabledItem.Checked = s.Enabled;
        slaboItem.Checked = s.Intensity == Intensity.Slabo;
        srednjeItem.Checked = s.Intensity == Intensity.Srednje;
        mecavaItem.Checked = s.Intensity == Intensity.Mecava;
        statsItem.Checked = s.ShowStats;
        plowsItem.Checked = s.Plows;
        gameItem.Checked = controller.GameMode;
        compatItem.Checked = s.FastRender;
        icon.Text = s.Enabled ? "Sneg na desktopu" : "Sneg na desktopu (pauza)";
    }

    public void Notify(string text)
    {
        icon.ShowBalloonTip(6000, "Sneg na desktopu", text, ToolTipIcon.Info);
    }

    public void Dispose()
    {
        icon.Visible = false;
        icon.ContextMenuStrip?.Dispose();
        icon.Dispose();
        iconImage.Dispose();
    }

    /// <summary>Crta pahulju za tray (bela sa tamnoplavom ivicom, vidi se na svetlom i tamnom taskbaru).</summary>
    private static Icon CreateSnowflakeIcon()
    {
        const int size = 32;
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var dark = new Pen(Color.FromArgb(255, 28, 66, 118), 4.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var light = new Pen(Color.White, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };

            foreach (var pen in new[] { dark, light })
            {
                var c = new PointF(size / 2f, size / 2f);
                for (int k = 0; k < 6; k++)
                {
                    double a = k * Math.PI / 3 - Math.PI / 2;
                    var end = new PointF(c.X + 12.5f * (float)Math.Cos(a), c.Y + 12.5f * (float)Math.Sin(a));
                    g.DrawLine(pen, c, end);

                    var mid = new PointF(c.X + 7.5f * (float)Math.Cos(a), c.Y + 7.5f * (float)Math.Sin(a));
                    foreach (double side in new[] { -0.75, 0.75 })
                    {
                        var tip = new PointF(mid.X + 4.5f * (float)Math.Cos(a + side), mid.Y + 4.5f * (float)Math.Sin(a + side));
                        g.DrawLine(pen, mid, tip);
                    }
                }
            }
        }

        IntPtr h = bmp.GetHicon();
        using var tmp = Icon.FromHandle(h);
        var result = (Icon)tmp.Clone();
        DestroyIcon(h);
        return result;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}
