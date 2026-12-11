using System;
using System.Collections.Generic;

namespace DesktopSnow;

internal readonly record struct WinInfo(IntPtr Hwnd, Native.RECT Rect, bool IsTaskbar);

/// <summary>
/// Pronalazi vidljive prozore najvišeg nivoa, redom od najgornjeg ka najdonjem (z-order),
/// na čije gornje ivice sneg može da padne.
/// </summary>
internal static class WindowScanner
{
    private static readonly uint OwnPid = (uint)Environment.ProcessId;

    public static List<WinInfo> Scan()
    {
        var list = new List<WinInfo>(64);
        Native.EnumWindows((h, _) =>
        {
            if (!Native.IsWindowVisible(h) || Native.IsIconic(h)) return true;

            Native.GetWindowThreadProcessId(h, out uint pid);
            if (pid == OwnPid) return true;
            if (Native.IsCloaked(h)) return true; // npr. prozori na drugim virtuelnim desktopovima

            string cls = Native.GetClassName(h);
            bool taskbar = cls is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
            if (!taskbar)
            {
                if (cls is "Progman" or "WorkerW") return true; // sam desktop
                long ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
                if ((ex & (Native.WS_EX_TOOLWINDOW | Native.WS_EX_TRANSPARENT)) != 0) return true;
                if (Native.GetWindowTextLength(h) == 0) return true;
            }

            var r = taskbar ? GetRect(h) : Native.GetVisibleBounds(h);
            if (r.Width < 80 || r.Height < 24) return true;

            list.Add(new WinInfo(h, r, taskbar));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private static Native.RECT GetRect(IntPtr h)
    {
        Native.GetWindowRect(h, out var r);
        return r;
    }

    /// <summary>Da li je prozor u fokusu preko celog monitora (igra, video, F11 u browseru)?</summary>
    public static bool IsForegroundFullscreen(Native.RECT monitor)
    {
        IntPtr fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        Native.GetWindowThreadProcessId(fg, out uint pid);
        if (pid == OwnPid) return false;

        string cls = Native.GetClassName(fg);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;

        // Običan maksimizovan prozor ima naslovnu traku; fullscreen aplikacije je nemaju.
        long style = Native.GetWindowLong(fg, Native.GWL_STYLE);
        if ((style & Native.WS_CAPTION) == Native.WS_CAPTION) return false;

        Native.GetWindowRect(fg, out var r);
        return r.Left <= monitor.Left && r.Top <= monitor.Top && r.Right >= monitor.Right && r.Bottom >= monitor.Bottom;
    }
}
