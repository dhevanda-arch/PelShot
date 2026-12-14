using System.Runtime.InteropServices;

namespace PelShot;

public static class NativeUiHelper
{
    public const string AppVersion = "2.6.0";
    public const string GitHubOwner = "dhevanda-arch";
    public const string GitHubRepo = "PelShot";

    public const int VkLButton = 0x01;
    public const int VkRButton = 0x02;
    public const int VkMButton = 0x04;

    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;
    private const int DwmwaUseImmersiveDarkMode = 20;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    public static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

    public const int WmNclButtonDown = 0xA1;
    public const int HtCaption = 0x2;

    public static void ApplyModernWindowStyle(IntPtr handle)
    {
        try
        {
            int dark = 1;
            _ = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));

            int round = DwmwcpRound;
            _ = DwmSetWindowAttribute(handle, DwmwaWindowCornerPreference, ref round, sizeof(int));
        }
        catch
        {
            // Ignore on older Windows versions that do not support DWM corner attributes
        }
    }

    public static void ForceActivateWindow(IntPtr targetHwnd)
    {
        try
        {
            IntPtr fgHwnd = GetForegroundWindow();
            uint currentThread = GetCurrentThreadId();
            uint fgThread = fgHwnd != IntPtr.Zero ? GetWindowThreadProcessId(fgHwnd, out _) : 0;

            bool attached = false;
            if (fgThread != 0 && fgThread != currentThread)
            {
                attached = AttachThreadInput(currentThread, fgThread, true);
            }

            try
            {
                BringWindowToTop(targetHwnd);
                SetForegroundWindow(targetHwnd);
                SetFocus(targetHwnd);
            }
            finally
            {
                if (attached)
                {
                    AttachThreadInput(currentThread, fgThread, false);
                }
            }
        }
        catch
        {
            SetForegroundWindow(targetHwnd);
        }
    }

    public static bool IsAnyMouseButtonPressed()
    {
        return (GetAsyncKeyState(VkLButton) & 0x8000) != 0
            || (GetAsyncKeyState(VkRButton) & 0x8000) != 0
            || (GetAsyncKeyState(VkMButton) & 0x8000) != 0;
    }

    public static Icon LoadAppIcon()
    {
        if (!string.IsNullOrEmpty(Environment.ProcessPath))
        {
            var extracted = Icon.ExtractAssociatedIcon(Environment.ProcessPath);
            if (extracted != null)
            {
                return extracted;
            }
        }
        return SystemIcons.Application;
    }

    public static int Scale(int logicalPx, float dpiScale) => (int)Math.Round(logicalPx * dpiScale);

    public static float ScaleF(float logicalPx, float dpiScale) => logicalPx * dpiScale;
}
