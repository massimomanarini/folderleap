using System.Runtime.InteropServices;
using System.Text;
using FolderLeap.Core;

namespace FolderLeap.App;

/// <summary>A standard file dialog of another program, recognized by <see cref="DialogClassifier"/>.</summary>
internal sealed record DialogTarget(IntPtr Window, DialogInfo Info, DialogSnapshot Snapshot, IntPtr NameBox, IntPtr ConfirmButton, IntPtr AddressBar)
{
    public DialogKind Kind => Info.Kind;

    public IDialogChannel CreateChannel() => new Win32DialogChannel(Window, NameBox, ConfirmButton, AddressBar);
}

/// <summary>
/// Looks at a window from outside and, if it is a standard file dialog, gives access to it.
/// Deciding what the window is and what to do with it is done in FolderLeap.Core; this file only asks Windows.
/// </summary>
internal static class FileDialogs
{
    const int MaxControls = 4000;
    const int MaxDepth = 32;

    /// <summary>Null when the window is not a file dialog FolderLeap knows how to drive.</summary>
    public static DialogTarget? Inspect(IntPtr window)
    {
        var described = Describe(window);
        if (described is null) return null;
        var (snapshot, handles) = described.Value;
        var info = DialogClassifier.Classify(snapshot);
        if (!info.IsFileDialog) return null;
        return new DialogTarget(window, info, snapshot,
            Handle(handles, info.FileNameControl), Handle(handles, info.ConfirmButton), Handle(handles, info.AddressControl));
    }

    /// <summary>Classes and identifiers of a dialog window and of everything inside it. Null for any other window.</summary>
    public static (DialogSnapshot Snapshot, IntPtr[] Handles)? Describe(IntPtr window)
    {
        if (window == IntPtr.Zero || !NativeMethods.IsWindow(window)) return null;
        string windowClass = ClassOf(window);
        if (!string.Equals(windowClass, DialogClassifier.DialogWindowClass, StringComparison.Ordinal)) return null;

        var handles = new List<IntPtr>();
        NativeMethods.EnumWindowsProc collect = (child, _) =>
        {
            handles.Add(child);
            return handles.Count < MaxControls;
        };
        NativeMethods.EnumChildWindows(window, collect, IntPtr.Zero);
        GC.KeepAlive(collect);

        var controls = new List<DialogControl>(handles.Count);
        foreach (var child in handles)
        {
            var ancestors = new List<string>();
            IntPtr parent = NativeMethods.GetAncestor(child, NativeMethods.GA_PARENT);
            for (int depth = 0; parent != IntPtr.Zero && parent != window && depth < MaxDepth; depth++)
            {
                ancestors.Add(ClassOf(parent));
                parent = NativeMethods.GetAncestor(parent, NativeMethods.GA_PARENT);
            }
            controls.Add(new DialogControl(ClassOf(child), NativeMethods.GetDlgCtrlID(child), NativeMethods.IsWindowVisible(child), ancestors));
        }
        return (new DialogSnapshot(windowClass, controls), handles.ToArray());
    }

    static IntPtr Handle(IntPtr[] handles, int index) => index >= 0 && index < handles.Length ? handles[index] : IntPtr.Zero;

    static string ClassOf(IntPtr window)
    {
        var name = new StringBuilder(260);
        int length = NativeMethods.GetClassName(window, name, name.Capacity);
        return length > 0 ? name.ToString() : "";
    }
}

/// <summary>
/// Talks to a dialog with ordinary window messages, each with a time limit, so a program that is busy
/// or does not answer can never block FolderLeap. Windows refuses these messages when the other program
/// runs as administrator: every method then reports failure and nothing is changed.
/// </summary>
internal sealed class Win32DialogChannel(IntPtr dialog, IntPtr nameBox, IntPtr confirmButton, IntPtr addressBar) : IDialogChannel
{
    public bool Exists => NativeMethods.IsWindow(dialog);

    public bool Enabled => NativeMethods.IsWindowEnabled(dialog);

    public string? ReadName() => nameBox == IntPtr.Zero ? null : WindowText.Read(nameBox);

    public bool WriteName(string text) => nameBox != IntPtr.Zero && WindowText.Write(nameBox, text);

    public string? ReadAddress() => addressBar == IntPtr.Zero ? null : WindowText.Read(addressBar);

    /// <summary>
    /// Tells the dialog that its own confirm button was pressed, and waits for the dialog to finish handling it.
    /// It is SENT, not posted, on purpose: only when the call comes back is it known that the dialog has
    /// done what it does with the name box, and only then may the proposed file name be put back.
    /// A posted confirm would be handled at some later moment, possibly after the name is back in the box,
    /// and a Save dialog would then save.
    /// </summary>
    public ConfirmResult Confirm(int timeoutMilliseconds)
    {
        if (confirmButton == IntPtr.Zero || !NativeMethods.IsWindow(dialog) || !NativeMethods.IsWindowEnabled(confirmButton))
            return ConfirmResult.NotDelivered;

        // WM_COMMAND: low word of wParam = control identifier, high word = BN_CLICKED (0), lParam = the button.
        IntPtr sent = NativeMethods.SendMessageTimeout(dialog, NativeMethods.WM_COMMAND, new IntPtr(NativeMethods.IDOK), confirmButton,
            NativeMethods.SMTO_ABORTIFHUNG, (uint)Math.Max(1, timeoutMilliseconds), out _);
        int error = Marshal.GetLastWin32Error();
        if (sent != IntPtr.Zero) return ConfirmResult.Processed;

        // Zero means "failed" or "no answer in time". Only two failures prove that the dialog never got the
        // message; anything else, a timeout included, leaves it possibly still on its way.
        return error is NativeMethods.ERROR_ACCESS_DENIED or NativeMethods.ERROR_INVALID_WINDOW_HANDLE
            ? ConfirmResult.NotDelivered
            : ConfirmResult.Unknown;
    }

    public void Wait(int milliseconds) => Thread.Sleep(milliseconds);
}

/// <summary>Reads and writes the text of another program's control, with a time limit on every call.</summary>
internal static class WindowText
{
    const uint ReadTimeoutMilliseconds = 700;
    const uint WriteTimeoutMilliseconds = 1500;
    const int MaxTextLength = 32767;

    public static string? Read(IntPtr window)
    {
        if (NativeMethods.SendMessageTimeout(window, NativeMethods.WM_GETTEXTLENGTH, IntPtr.Zero, IntPtr.Zero,
                NativeMethods.SMTO_ABORTIFHUNG, ReadTimeoutMilliseconds, out IntPtr lengthResult) == IntPtr.Zero)
            return null;
        long length = lengthResult.ToInt64();
        if (length < 0 || length > MaxTextLength) return null;

        int capacity = (int)length + 2;                                 // characters, terminator included
        IntPtr buffer = Marshal.AllocHGlobal(capacity * sizeof(char));
        try
        {
            Marshal.WriteInt16(buffer, 0);
            if (NativeMethods.SendMessageTimeout(window, NativeMethods.WM_GETTEXT, new IntPtr(capacity), buffer,
                    NativeMethods.SMTO_ABORTIFHUNG, ReadTimeoutMilliseconds, out IntPtr copiedResult) == IntPtr.Zero)
                return null;
            long copied = copiedResult.ToInt64();
            if (copied < 0 || copied >= capacity) return null;
            return Marshal.PtrToStringUni(buffer, (int)copied);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public static bool Write(IntPtr window, string text)
    {
        IntPtr buffer = Marshal.StringToHGlobalUni(text);
        try
        {
            return NativeMethods.SendMessageTimeout(window, NativeMethods.WM_SETTEXT, IntPtr.Zero, buffer,
                       NativeMethods.SMTO_ABORTIFHUNG, WriteTimeoutMilliseconds, out IntPtr accepted) != IntPtr.Zero
                   && accepted != IntPtr.Zero;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
