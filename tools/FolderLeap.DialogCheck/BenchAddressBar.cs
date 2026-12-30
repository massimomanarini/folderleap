using System.Runtime.InteropServices;
using FolderLeap.App;
using FolderLeap.Core;

namespace FolderLeap.DialogCheck;

/// <summary>How the address bar of a file dialog is asked to become a text box.</summary>
internal enum AddressActivation
{
    /// <summary>The F4 key as a message posted to the dialog window. No real input.</summary>
    PostF4ToDialog,
    /// <summary>The F4 key as a message posted to the control that has the keyboard focus. No real input.</summary>
    PostF4ToFocus,
    /// <summary>Mouse button messages posted to the empty part of the address bar itself. No real input, pointer not moved.</summary>
    MouseMessageOnBar,
    /// <summary>Real simulated keys Ctrl+L. Only with the dialog verified as the foreground window.</summary>
    InputCtrlL,
    /// <summary>Real simulated keys Alt+D. Only with the dialog verified as the foreground window.</summary>
    InputAltD,
    /// <summary>Real simulated key F4. Only with the dialog verified as the foreground window.</summary>
    InputF4,
}

/// <summary>How Enter reaches the address text box.</summary>
internal enum AddressEnter
{
    /// <summary>
    /// The key is handed straight to the address text box. It never passes through the dialog's own
    /// handling of keys, which is where Enter means "press the default button".
    /// </summary>
    SendKeyToBox,
    /// <summary>The key is posted to the address text box, and only if that box has the keyboard focus.</summary>
    PostKeyToBox,
    /// <summary>A real simulated Enter, only if the dialog is in front and the address text box has the focus.</summary>
    InputEnter,
}

/// <summary>
/// The address bar of a standard file dialog, driven in one of several ways, for experiments only
/// (DialogCheck --bench). The application has its own channel with the single way that was chosen, and
/// contains none of the simulated input found here.
/// </summary>
internal sealed class BenchAddressBarChannel(DialogTarget target, AddressActivation activation, AddressEnter enter) : IAddressBarChannel
{
    const uint TimeoutMilliseconds = 1500;
    const int ScanF4 = 0x3E, ScanReturn = 0x1C, ScanEscape = 0x01;
    IntPtr _box;

    /// <summary>What happened, in a few words, for the report of the check tool. No names, no paths.</summary>
    public List<string> Notes { get; } = [];

    public bool Exists => NativeMethods.IsWindow(target.Window);

    public bool Enabled => NativeMethods.IsWindowEnabled(target.Window);

    public string? ReadName() => target.NameBox == IntPtr.Zero ? null : WindowText.Read(target.NameBox);

    public string? ReadAddress() => target.AddressBar == IntPtr.Zero ? null : WindowText.Read(target.AddressBar);

    public bool Activate()
    {
        switch (activation)
        {
            case AddressActivation.PostF4ToDialog:
                return PostKey(target.Window, NativeMethods.VK_F4, ScanF4);
            case AddressActivation.PostF4ToFocus:
                IntPtr focus = FocusedWindow();
                Notes.Add(focus == IntPtr.Zero ? "no focused control, F4 to the dialog" : "F4 to the focused control");
                return PostKey(focus == IntPtr.Zero ? target.Window : focus, NativeMethods.VK_F4, ScanF4);
            case AddressActivation.MouseMessageOnBar:
                return PostClickOnBar();
            case AddressActivation.InputCtrlL:
                return DialogIsInFront() && SendKeys(BenchNative.VK_CONTROL, 'L');
            case AddressActivation.InputAltD:
                return DialogIsInFront() && SendKeys(BenchNative.VK_MENU, 'D');
            case AddressActivation.InputF4:
                return DialogIsInFront() && SendKeys(0, NativeMethods.VK_F4);
            default:
                return false;
        }
    }

    public bool AddressBoxReady()
    {
        _box = AddressBar.FindTextBox(target.Window);
        return _box != IntPtr.Zero;
    }

    public string? ReadAddressBox() => _box == IntPtr.Zero ? null : WindowText.Read(_box);

    public bool WriteAddressBox(string text) => _box != IntPtr.Zero && WindowText.Write(_box, text);

    public bool PressEnterInAddressBox()
    {
        if (_box == IntPtr.Zero || !NativeMethods.IsWindow(_box)) return false;
        switch (enter)
        {
            case AddressEnter.SendKeyToBox:
                // Sent, not posted: the text box handles the key itself, and FolderLeap knows when it is done.
                bool down = SendKey(_box, NativeMethods.WM_KEYDOWN, NativeMethods.VK_RETURN, ScanReturn, false);
                SendKey(_box, NativeMethods.WM_KEYUP, NativeMethods.VK_RETURN, ScanReturn, true);
                return down;
            case AddressEnter.PostKeyToBox:
                if (FocusedWindow() != _box) { Notes.Add("Enter not posted: the focus is not in the address box"); return false; }
                return PostKey(_box, NativeMethods.VK_RETURN, ScanReturn);
            case AddressEnter.InputEnter:
                if (!DialogIsInFront()) return false;
                if (FocusedWindow() != _box) { Notes.Add("Enter not typed: the focus is not in the address box"); return false; }
                return SendKeys(0, NativeMethods.VK_RETURN);
            default:
                return false;
        }
    }

    public void CancelAddressBox()
    {
        if (_box == IntPtr.Zero || !NativeMethods.IsWindow(_box)) return;
        // Escape goes to the address text box only: it ends the editing and does nothing else.
        SendKey(_box, NativeMethods.WM_KEYDOWN, NativeMethods.VK_ESCAPE, ScanEscape, false);
        SendKey(_box, NativeMethods.WM_KEYUP, NativeMethods.VK_ESCAPE, ScanEscape, true);
    }

    public void Wait(int milliseconds) => Thread.Sleep(milliseconds);

    IntPtr FocusedWindow()
    {
        uint thread = NativeMethods.GetWindowThreadProcessId(target.Window, out _);
        if (thread == 0) return IntPtr.Zero;
        var info = new BenchNative.GUITHREADINFO { cbSize = Marshal.SizeOf<BenchNative.GUITHREADINFO>() };
        return BenchNative.GetGUIThreadInfo(thread, ref info) ? info.hwndFocus : IntPtr.Zero;
    }

    /// <summary>Real keys go to whatever window is in front: they are typed only when that window is the dialog.</summary>
    bool DialogIsInFront()
    {
        if (NativeMethods.GetForegroundWindow() == target.Window) return true;
        NativeMethods.SetForegroundWindow(target.Window);
        Thread.Sleep(150);
        if (NativeMethods.GetForegroundWindow() == target.Window) return true;
        Notes.Add("no real keys: the dialog is not the window in front");
        return false;
    }

    static bool PostKey(IntPtr window, int virtualKey, int scanCode)
    {
        bool down = NativeMethods.PostMessage(window, NativeMethods.WM_KEYDOWN, new IntPtr(virtualKey), KeyData(scanCode, false));
        NativeMethods.PostMessage(window, NativeMethods.WM_KEYUP, new IntPtr(virtualKey), KeyData(scanCode, true));
        return down;
    }

    static bool SendKey(IntPtr window, uint message, int virtualKey, int scanCode, bool up) =>
        AddressBar.SendKey(window, message, virtualKey, scanCode, up);

    static IntPtr KeyData(int scanCode, bool up) => AddressBar.KeyData(scanCode, up);

    /// <summary>Presses an optional modifier and a key, and releases them in reverse order.</summary>
    static bool SendKeys(int modifier, int key)
    {
        var inputs = new List<BenchNative.INPUT>();
        if (modifier != 0) inputs.Add(Key(modifier, false));
        inputs.Add(Key(key, false));
        inputs.Add(Key(key, true));
        if (modifier != 0) inputs.Add(Key(modifier, true));
        var array = inputs.ToArray();
        return BenchNative.SendInput((uint)array.Length, array, Marshal.SizeOf<BenchNative.INPUT>()) == array.Length;
    }

    static BenchNative.INPUT Key(int virtualKey, bool up) => new()
    {
        type = BenchNative.INPUT_KEYBOARD,
        u = new BenchNative.INPUTUNION
        {
            ki = new BenchNative.KEYBDINPUT { wVk = (ushort)virtualKey, dwFlags = up ? BenchNative.KEYEVENTF_KEYUP : 0 },
        },
    };

    /// <summary>A click, as messages, on the part of the address bar to the right of the last folder button.</summary>
    bool PostClickOnBar()
    {
        if (target.AddressBar == IntPtr.Zero) return false;
        IntPtr bar = NativeMethods.GetAncestor(target.AddressBar, NativeMethods.GA_PARENT);      // "Breadcrumb Parent"
        if (bar == IntPtr.Zero || bar == target.Window) return false;
        if (!BenchNative.GetClientRect(bar, out var area) || area.Right < 20 || area.Bottom < 4) return false;
        int x = area.Right - 8, y = area.Bottom / 2;
        var position = new IntPtr((y << 16) | (x & 0xFFFF));
        bool down = NativeMethods.PostMessage(bar, BenchNative.WM_LBUTTONDOWN, new IntPtr(1), position);      // MK_LBUTTON
        NativeMethods.PostMessage(bar, BenchNative.WM_LBUTTONUP, IntPtr.Zero, position);
        return down;
    }
}

/// <summary>Windows functions used only by the experiments: simulated input and focus inspection.</summary>
internal static class BenchNative
{
    public const uint WM_LBUTTONDOWN = 0x0201;
    public const uint WM_LBUTTONUP = 0x0202;
    public const int VK_CONTROL = 0x11;
    public const int VK_MENU = 0x12;        // Alt
    public const uint INPUT_KEYBOARD = 1;
    public const uint KEYEVENTF_KEYUP = 0x0002;

    // BOOL GetClientRect(HWND hWnd, LPRECT lpRect);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    // BOOL GetGUIThreadInfo(DWORD idThread, PGUITHREADINFO pgui);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

    // UINT SendInput(UINT cInputs, LPINPUT pInputs, int cbSize);
    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint SendInput(uint cInputs, INPUT[] pInputs, int cbSize);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GUITHREADINFO
    {
        public int cbSize;
        public uint flags;
        public IntPtr hwndActive;
        public IntPtr hwndFocus;
        public IntPtr hwndCapture;
        public IntPtr hwndMenuOwner;
        public IntPtr hwndMoveSize;
        public IntPtr hwndCaret;
        public RECT rcCaret;
    }

    // INPUT is a tagged union; the mouse member is declared too because it is the largest and fixes the size.
    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT
    {
        public uint type;
        public INPUTUNION u;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct INPUTUNION
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }
}
