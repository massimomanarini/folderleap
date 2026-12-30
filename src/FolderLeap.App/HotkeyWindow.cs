using FolderLeap.Core;

namespace FolderLeap.App;

/// <summary>
/// Invisible window that owns the global shortcut. RegisterHotKey is enough:
/// no keyboard hook is installed, so nothing watches what the user types.
/// </summary>
internal sealed class HotkeyWindow : NativeWindow, IDisposable
{
    const int HotkeyId = 1;
    bool _registered;

    public HotkeyWindow()
    {
        CreateHandle(new CreateParams());
    }

    public event EventHandler? Pressed;

    /// <summary>Returns false when the shortcut is already taken by another program.</summary>
    public bool Register(Hotkey hotkey)
    {
        Unregister();
        _registered = NativeMethods.RegisterHotKey(
            Handle, HotkeyId, (uint)hotkey.Modifiers | NativeMethods.MOD_NOREPEAT, (uint)hotkey.VirtualKey);
        return _registered;
    }

    public void Unregister()
    {
        if (!_registered) return;
        NativeMethods.UnregisterHotKey(Handle, HotkeyId);
        _registered = false;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_HOTKEY && m.WParam.ToInt64() == HotkeyId)
            Pressed?.Invoke(this, EventArgs.Empty);
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        Unregister();
        DestroyHandle();
    }
}
