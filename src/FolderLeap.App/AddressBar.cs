using FolderLeap.Core;

namespace FolderLeap.App;

/// <summary>
/// The address bar of a standard file dialog: the way FolderLeap moves a Save dialog to a folder.
///
/// Chosen from 18 combinations tried on real Windows 11 dialogs (30 December 2026, tools/FolderLeap.DialogCheck
/// --bench). This one uses window messages only: the F4 key posted to the dialog makes the bar a text
/// box, and Enter is SENT to that text box and to nothing else. A sent key is handled by the box itself;
/// it never passes through the dialog's own handling of keys, which is where Enter would mean "press Save".
/// No keyboard or mouse input is simulated. The file name box is only read, and no button is pressed.
/// </summary>
internal sealed class Win32AddressBarChannel(DialogTarget target) : IAddressBarChannel
{
    const int ScanF4 = 0x3E, ScanReturn = 0x1C, ScanEscape = 0x01;
    IntPtr _box;

    public bool Exists => NativeMethods.IsWindow(target.Window);

    public bool Enabled => NativeMethods.IsWindowEnabled(target.Window);

    public string? ReadName() => target.NameBox == IntPtr.Zero ? null : WindowText.Read(target.NameBox);

    public string? ReadAddress() => target.AddressBar == IntPtr.Zero ? null : WindowText.Read(target.AddressBar);

    public bool Activate()
    {
        bool down = NativeMethods.PostMessage(target.Window, NativeMethods.WM_KEYDOWN, new IntPtr(NativeMethods.VK_F4), KeyData(ScanF4, false));
        NativeMethods.PostMessage(target.Window, NativeMethods.WM_KEYUP, new IntPtr(NativeMethods.VK_F4), KeyData(ScanF4, true));
        return down;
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
        // The answer of the first call is not used: if the folder is slow to open, or the dialog answers
        // with a message of its own, the call returns late or not at all, and Enter was pressed all the same.
        // What happened is read afterwards from the address bar. In this box Enter can only navigate.
        AddressBar.SendKey(_box, NativeMethods.WM_KEYDOWN, NativeMethods.VK_RETURN, ScanReturn, false);
        if (NativeMethods.IsWindow(_box)) AddressBar.SendKey(_box, NativeMethods.WM_KEYUP, NativeMethods.VK_RETURN, ScanReturn, true);
        return true;
    }

    public void CancelAddressBox()
    {
        // Only a text box found by FindTextBox is ever sent a key: Escape ends its editing and does nothing else.
        if (_box == IntPtr.Zero || !NativeMethods.IsWindow(_box)) return;
        AddressBar.SendKey(_box, NativeMethods.WM_KEYDOWN, NativeMethods.VK_ESCAPE, ScanEscape, false);
        AddressBar.SendKey(_box, NativeMethods.WM_KEYUP, NativeMethods.VK_ESCAPE, ScanEscape, true);
    }

    public void Wait(int milliseconds) => Thread.Sleep(milliseconds);

    static IntPtr KeyData(int scanCode, bool up) => AddressBar.KeyData(scanCode, up);
}

/// <summary>Pieces shared by the application and by the check tool.</summary>
internal static class AddressBar
{
    /// <summary>
    /// The text box that the address bar shows while it is being edited: an Edit inside a ComboBoxEx32
    /// inside "Address Band Root". Zero while the bar shows the path as buttons, because then it does not exist.
    /// </summary>
    public static IntPtr FindTextBox(IntPtr dialog)
    {
        var described = FileDialogs.Describe(dialog);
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

    /// <summary>Hands a key message straight to one window and waits until that window has dealt with it.</summary>
    public static bool SendKey(IntPtr window, uint message, int virtualKey, int scanCode, bool up) =>
        NativeMethods.SendMessageTimeout(window, message, new IntPtr(virtualKey), KeyData(scanCode, up),
            NativeMethods.SMTO_ABORTIFHUNG, 5000, out _) != IntPtr.Zero;

    /// <summary>lParam of a key message: repeat count 1, the scan code, and for a key release the two "was down, going up" bits.</summary>
    public static IntPtr KeyData(int scanCode, bool up)
    {
        long data = 1 | ((long)scanCode << 16);
        if (up) data |= 0xC0000000L;
        return new IntPtr(data);
    }
}
