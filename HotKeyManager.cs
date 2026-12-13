using System.Runtime.InteropServices;

namespace PelShot;

public sealed class HotKeyManager : NativeWindow, IDisposable
{
    private const int WmHotKey = 0x0312;
    private const int HotKeyId = 9001;

    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public event Action? HotKeyPressed;

    public HotKeyManager()
    {
        CreateHandle(new CreateParams());
    }

    public bool Register(uint modifiers, Keys key)
    {
        return RegisterHotKey(Handle, HotKeyId, modifiers, (uint)key);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotKey && m.WParam.ToInt32() == HotKeyId)
        {
            HotKeyPressed?.Invoke();
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        UnregisterHotKey(Handle, HotKeyId);
        DestroyHandle();
    }
}
