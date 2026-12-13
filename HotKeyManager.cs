using System.Runtime.InteropServices;

namespace PelShot;

public sealed class HotKeyManager : NativeWindow, IDisposable
{
    private const int WmHotKey = 0x0312;

    public const int HotKeyCaptureScreen = 9001;
    public const int HotKeyCaptureWebsite = 9002;

    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private readonly List<int> _registeredIds = new();

    public event Action<int>? HotKeyPressed;

    public HotKeyManager()
    {
        CreateHandle(new CreateParams());
    }

    public bool Register(int id, uint modifiers, Keys key)
    {
        bool ok = RegisterHotKey(Handle, id, modifiers, (uint)key);
        if (ok && !_registeredIds.Contains(id))
        {
            _registeredIds.Add(id);
        }
        return ok;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotKey)
        {
            int id = m.WParam.ToInt32();
            if (_registeredIds.Contains(id))
            {
                HotKeyPressed?.Invoke(id);
            }
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        foreach (int id in _registeredIds)
        {
            UnregisterHotKey(Handle, id);
        }
        _registeredIds.Clear();
        DestroyHandle();
    }
}
