using System.Runtime.InteropServices;

namespace PelShot;

public static class NativeUiHelper
{
    public const string AppVersion = "2.4.0";
    public const string GitHubOwner = "dhevanda-arch";
    public const string GitHubRepo = "PelShot";

    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;
    private const int DwmwaUseImmersiveDarkMode = 20;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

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
