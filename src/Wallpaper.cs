using System.Runtime.InteropServices;

namespace PsCircle;

public sealed record MonitorInfo(int Index, string Id, int Left, int Top, int Width, int Height, bool Primary);

/// <summary>Per-monitor wallpaper via the Windows 8+ IDesktopWallpaper COM API, with a SystemParametersInfo fallback.</summary>
public static class Wallpaper
{
    public static List<MonitorInfo> Monitors()
    {
        var list = new List<MonitorInfo>();
        IDesktopWallpaper dw;
        try
        {
            dw = (IDesktopWallpaper)new DesktopWallpaperClass();
        }
        catch (Exception ex)
        {
            Log.Warn("IDesktopWallpaper unavailable (" + ex.Message + "); falling back to primary screen only");
            var b = System.Windows.Forms.Screen.PrimaryScreen?.Bounds ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
            list.Add(new MonitorInfo(0, "", b.Left, b.Top, b.Width, b.Height, true));
            return list;
        }

        uint n = dw.GetMonitorDevicePathCount();
        int idx = 0;
        for (uint i = 0; i < n; i++)
        {
            string id;
            RECT r;
            try
            {
                id = dw.GetMonitorDevicePathAt(i);
                if (string.IsNullOrEmpty(id)) continue;
                r = dw.GetMonitorRECT(id);   // fails (E_FAIL) for disconnected / phantom monitors
            }
            catch (COMException)
            {
                continue;
            }
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            if (w <= 0 || h <= 0) continue;
            list.Add(new MonitorInfo(idx++, id, r.Left, r.Top, w, h, r.Left == 0 && r.Top == 0));
        }
        return list;
    }

    public static void Set(MonitorInfo mon, string path)
    {
        try
        {
            var dw = (IDesktopWallpaper)new DesktopWallpaperClass();
            if (!string.IsNullOrEmpty(mon.Id))
            {
                dw.SetWallpaper(mon.Id, path);
                return;
            }
        }
        catch (Exception ex)
        {
            Log.Warn("IDesktopWallpaper.SetWallpaper failed: " + ex.Message + "; using SystemParametersInfo");
        }

        if (!SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, path, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE))
            throw new InvalidOperationException("SystemParametersInfo failed: " + Marshal.GetLastWin32Error());
    }

    /// <summary>Ask the shell to fill each monitor with its image (images are rendered at native size anyway).</summary>
    public static void SetFillPosition()
    {
        try
        {
            var dw = (IDesktopWallpaper)new DesktopWallpaperClass();
            dw.SetPosition(DESKTOP_WALLPAPER_POSITION.DWPOS_FILL);
        }
        catch (Exception ex)
        {
            Log.Warn("SetPosition failed: " + ex.Message);
        }
    }

    // ------------------------------------------------------------------
    private const uint SPI_SETDESKWALLPAPER = 0x0014;
    private const uint SPIF_UPDATEINIFILE = 0x01;
    private const uint SPIF_SENDCHANGE = 0x02;

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, string pvParam, uint fWinIni);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    private enum DESKTOP_WALLPAPER_POSITION
    {
        DWPOS_CENTER = 0, DWPOS_TILE = 1, DWPOS_STRETCH = 2, DWPOS_FIT = 3, DWPOS_FILL = 4, DWPOS_SPAN = 5,
    }

    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorID, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorID);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint monitorIndex);
        uint GetMonitorDevicePathCount();
        RECT GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorID);
        void SetBackgroundColor(uint color);
        uint GetBackgroundColor();
        void SetPosition(DESKTOP_WALLPAPER_POSITION position);
        DESKTOP_WALLPAPER_POSITION GetPosition();
    }

    [ComImport, Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")]
    private class DesktopWallpaperClass { }
}
