using System.Runtime.InteropServices;

namespace PelShot;

public sealed class HotKeyManager : NativeWindow, IDisposable
{
    private const int WmHotKey = 0x0312;
    private const int HotKeyIdCtrlShiftS = 9001;
    private const int HotKeyIdPrintScreen = 9002;

    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private readonly List<int> _registeredIds = new();

    public event Action? HotKeyPressed;

    public HotKeyManager()
    {
        CreateHandle(new CreateParams());
    }

    public List<string> ApplyMode(ShortcutMode mode)
    {
        UnregisterAll();
        var failed = new List<string>();

        if (mode is ShortcutMode.CtrlShiftS or ShortcutMode.Both)
        {
            if (RegisterHotKey(Handle, HotKeyIdCtrlShiftS, ModControl | ModShift, (uint)Keys.S))
            {
                _registeredIds.Add(HotKeyIdCtrlShiftS);
            }
            else
            {
                failed.Add("Ctrl+Shift+S");
            }
        }

        if (mode is ShortcutMode.PrintScreen or ShortcutMode.Both)
        {
            if (RegisterHotKey(Handle, HotKeyIdPrintScreen, 0, (uint)Keys.PrintScreen))
            {
                _registeredIds.Add(HotKeyIdPrintScreen);
            }
            else
            {
                failed.Add("PrintScreen");
            }
        }

        return failed;
    }

    public void UnregisterAll()
    {
        foreach (int id in _registeredIds)
        {
            UnregisterHotKey(Handle, id);
        }
        _registeredIds.Clear();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotKey)
        {
            int id = m.WParam.ToInt32();
            if (_registeredIds.Contains(id))
            {
                HotKeyPressed?.Invoke();
            }
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        UnregisterAll();
        DestroyHandle();
    }
}
