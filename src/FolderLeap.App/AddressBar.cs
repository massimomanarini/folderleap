using System.Runtime.InteropServices;
using FolderLeap.Core;

namespace FolderLeap.App;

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
/// The address bar of a standard file dialog, driven in one of several ways. Which combination works is
/// established on real Windows by tools/FolderLeap.DialogCheck; the application uses none of this until then.
/// Nothing in this class reads or writes the file name box except to read it, and nothing presses a button.
/// </summary>
internal sealed class Win32AddressBarChannel(DialogTarget target, AddressActivation activation, AddressEnter enter) : IAddressBarChannel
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
                return DialogIsInFront() && SendKeys(NativeMethods.VK_CONTROL, 'L');
            case AddressActivation.InputAltD:
                return DialogIsInFront() && SendKeys(NativeMethods.VK_MENU, 'D');
            case AddressActivation.InputF4:
                return DialogIsInFront() && SendKeys(0, NativeMethods.VK_F4);
            default:
                return false;
        }
    }

    public bool AddressBoxReady()
    {
        _box = FindAddressBox();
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

    /// <summary>The text box that the address bar shows while it is being edited; zero while it shows the path as buttons.</summary>
    IntPtr FindAddressBox()
    {
        var described = FileDialogs.Describe(target.Window);
        if (described is null) return IntPtr.Zero;
        var (snapshot, handles) = described.Value;
        for (int i = 0; i < snapshot.Controls.Count; i++)
        {
            var control = snapshot.Controls[i];
            if (!control.Visible || !string.Equals(control.ClassName, "Edit", StringComparison.OrdinalIgnoreCase)) continue;
            bool inCombo = false, inAddressBand = false;
            foreach (var ancestor in control.AncestorClasses)
            {
                if (string.Equals(ancestor, "ComboBoxEx32", StringComparison.OrdinalIgnoreCase)) inCombo = true;
                if (string.Equals(ancestor, "Address Band Root", StringComparison.OrdinalIgnoreCase)) inAddressBand = true;
            }
            if (inCombo && inAddressBand) return handles[i];
        }
        return IntPtr.Zero;
    }

    IntPtr FocusedWindow()
    {
        uint thread = NativeMethods.GetWindowThreadProcessId(target.Window, out _);
        if (thread == 0) return IntPtr.Zero;
        var info = new NativeMethods.GUITHREADINFO { cbSize = Marshal.SizeOf<NativeMethods.GUITHREADINFO>() };
        return NativeMethods.GetGUIThreadInfo(thread, ref info) ? info.hwndFocus : IntPtr.Zero;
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
        NativeMethods.SendMessageTimeout(window, message, new IntPtr(virtualKey), KeyData(scanCode, up),
            NativeMethods.SMTO_ABORTIFHUNG, 5000, out _) != IntPtr.Zero;

    /// <summary>lParam of a key message: repeat count 1, the scan code, and for a key release the two "was down, going up" bits.</summary>
    static IntPtr KeyData(int scanCode, bool up)
    {
        long data = 1 | ((long)scanCode << 16);
        if (up) data |= 0xC0000000L;
        return new IntPtr(data);
    }

    /// <summary>Presses an optional modifier and a key, and releases them in reverse order.</summary>
    static bool SendKeys(int modifier, int key)
    {
        var inputs = new List<NativeMethods.INPUT>();
        if (modifier != 0) inputs.Add(Key(modifier, false));
        inputs.Add(Key(key, false));
        inputs.Add(Key(key, true));
        if (modifier != 0) inputs.Add(Key(modifier, true));
        var array = inputs.ToArray();
        return NativeMethods.SendInput((uint)array.Length, array, Marshal.SizeOf<NativeMethods.INPUT>()) == array.Length;
    }

    static NativeMethods.INPUT Key(int virtualKey, bool up) => new()
    {
        type = NativeMethods.INPUT_KEYBOARD,
        u = new NativeMethods.INPUTUNION
        {
            ki = new NativeMethods.KEYBDINPUT { wVk = (ushort)virtualKey, dwFlags = up ? NativeMethods.KEYEVENTF_KEYUP : 0 },
        },
    };

    /// <summary>A click, as messages, on the part of the address bar to the right of the last folder button.</summary>
    bool PostClickOnBar()
    {
        if (target.AddressBar == IntPtr.Zero) return false;
        IntPtr bar = NativeMethods.GetAncestor(target.AddressBar, NativeMethods.GA_PARENT);      // "Breadcrumb Parent"
        if (bar == IntPtr.Zero || bar == target.Window) return false;
        if (!NativeMethods.GetClientRect(bar, out var area) || area.Right < 20 || area.Bottom < 4) return false;
        int x = area.Right - 8, y = area.Bottom / 2;
        var position = new IntPtr((y << 16) | (x & 0xFFFF));
        bool down = NativeMethods.PostMessage(bar, NativeMethods.WM_LBUTTONDOWN, new IntPtr(1), position);      // MK_LBUTTON
        NativeMethods.PostMessage(bar, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, position);
        return down;
    }
}
