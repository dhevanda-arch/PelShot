using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace PelShot;

public sealed class SnapTarget
{
    public IntPtr WindowHandle { get; init; }
    public string Title { get; init; } = string.Empty;
    public string AppLabel { get; init; } = string.Empty;
    public bool IsBrowser { get; init; }
    public Rectangle WindowBounds { get; init; }
    public Rectangle ContentBounds { get; init; }
    public Rectangle ScreenContentBounds { get; init; }
}

public static class WindowDetector
{
    private const int DwmwaExtendedFrameBounds = 9;
    private const int DwmwaCloaked = 14;
    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x00000080L;

    private static readonly HashSet<string> BrowserProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "msedge", "chrome", "brave", "opera", "vivaldi", "firefox", "arc", "zen", "waterfox", "floorp"
    };

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RectStruct
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public Rectangle ToRectangle() => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RectStruct lpRect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RectStruct pvAttribute, int cbAttribute);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    public static List<SnapTarget> CaptureVisibleTargets(Rectangle virtualScreen)
    {
        var results = new List<SnapTarget>();
        int currentPid = Environment.ProcessId;

        EnumWindows((hWnd, lParam) =>
        {
            if (!IsWindowVisible(hWnd) || IsIconic(hWnd)) return true;

            // Skip cloaked UWP/virtual-desktop windows
            if (DwmGetWindowAttribute(hWnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
            {
                return true;
            }

            // Skip tool windows
            long exStyle = GetWindowLongPtr(hWnd, GwlExStyle).ToInt64();
            if ((exStyle & WsExToolWindow) != 0) return true;

            GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid == 0 || pid == currentPid) return true;

            string title = ReadWindowText(hWnd);
            if (string.IsNullOrWhiteSpace(title)) return true;

            string className = ReadClassName(hWnd);
            if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            {
                return true;
            }

            Rectangle screenRect = GetAccurateWindowRect(hWnd);
            if (screenRect.Width < 120 || screenRect.Height < 80) return true;

            // Clamp to virtual screen
            Rectangle clippedScreen = Rectangle.Intersect(screenRect, virtualScreen);
            if (clippedScreen.Width < 120 || clippedScreen.Height < 80) return true;

            string procName = TryGetProcessName((int)pid);
            bool isBrowser = !string.IsNullOrEmpty(procName) && BrowserProcessNames.Contains(procName);

            Rectangle screenContentRect = isBrowser
                ? DetectBrowserContentBounds(hWnd, clippedScreen)
                : clippedScreen;

            Rectangle localWin = OffsetToOverlay(clippedScreen, virtualScreen);
            Rectangle localContent = OffsetToOverlay(screenContentRect, virtualScreen);

            results.Add(new SnapTarget
            {
                WindowHandle = hWnd,
                Title = title,
                AppLabel = isBrowser ? FormatBrowserName(procName) : title,
                IsBrowser = isBrowser,
                WindowBounds = localWin,
                ContentBounds = localContent,
                ScreenContentBounds = screenContentRect
            });

            return true;
        }, IntPtr.Zero);

        return results;
    }

    public static SnapTarget? FindActiveBrowser(List<SnapTarget> targets, IntPtr foregroundHwnd)
    {
        if (foregroundHwnd != IntPtr.Zero)
        {
            var fgMatch = targets.FirstOrDefault(t => t.WindowHandle == foregroundHwnd && t.IsBrowser);
            if (fgMatch != null) return fgMatch;
        }
        return targets.FirstOrDefault(t => t.IsBrowser);
    }

    private static Rectangle DetectBrowserContentBounds(IntPtr browserHwnd, Rectangle windowScreenRect)
    {
        Rectangle bestChild = Rectangle.Empty;

        EnumChildWindows(browserHwnd, (childHwnd, lParam) =>
        {
            if (!IsWindowVisible(childHwnd)) return true;
            string cls = ReadClassName(childHwnd);
            if (string.Equals(cls, "Chrome_RenderWidgetHostHWND", StringComparison.OrdinalIgnoreCase))
            {
                if (GetWindowRect(childHwnd, out var cr))
                {
                    var rect = Rectangle.Intersect(cr.ToRectangle(), windowScreenRect);
                    if (rect.Width > bestChild.Width && rect.Height > 120)
                    {
                        bestChild = rect;
                    }
                }
            }
            return true;
        }, IntPtr.Zero);

        // Validate that the Chromium render widget actually excludes the top tab/address bar
        if (bestChild.Width > 200 && bestChild.Height > 150 && bestChild.Top > windowScreenRect.Top + 32)
        {
            return bestChild;
        }

        // Clean DPI-aware fallback for Firefox or modern Chromium without separate child HWND
        int topChrome = Math.Clamp((int)(windowScreenRect.Height * 0.10), 76, 118);
        int sideInset = 2;
        int bottomInset = 2;
        int contentHeight = Math.Max(100, windowScreenRect.Height - topChrome - bottomInset);
        return new Rectangle(
            windowScreenRect.Left + sideInset,
            windowScreenRect.Top + topChrome,
            Math.Max(100, windowScreenRect.Width - sideInset * 2),
            contentHeight);
    }

    private static Rectangle GetAccurateWindowRect(IntPtr hWnd)
    {
        if (DwmGetWindowAttribute(hWnd, DwmwaExtendedFrameBounds, out RectStruct dwmRect, Marshal.SizeOf<RectStruct>()) == 0)
        {
            var r = dwmRect.ToRectangle();
            if (r.Width > 0 && r.Height > 0) return r;
        }

        if (GetWindowRect(hWnd, out RectStruct winRect))
        {
            return winRect.ToRectangle();
        }

        return Rectangle.Empty;
    }

    private static Rectangle OffsetToOverlay(Rectangle screenRect, Rectangle virtualScreen)
    {
        return new Rectangle(
            screenRect.X - virtualScreen.X,
            screenRect.Y - virtualScreen.Y,
            screenRect.Width,
            screenRect.Height);
    }

    private static string ReadWindowText(IntPtr hWnd)
    {
        var sb = new StringBuilder(256);
        int len = GetWindowText(hWnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString() : string.Empty;
    }

    private static string ReadClassName(IntPtr hWnd)
    {
        var sb = new StringBuilder(128);
        int len = GetClassName(hWnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString() : string.Empty;
    }

    private static string TryGetProcessName(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            return proc.ProcessName;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string FormatBrowserName(string procName) => procName.ToLowerInvariant() switch
    {
        "msedge" => "Microsoft Edge",
        "chrome" => "Google Chrome",
        "brave" => "Brave Browser",
        "firefox" => "Firefox",
        "opera" => "Opera",
        "vivaldi" => "Vivaldi",
        "arc" => "Arc Browser",
        _ => procName
    };
}
