namespace FolderLeap.Core;

/// <summary>One child window of a dialog, as seen from outside the program that owns it.</summary>
/// <param name="ClassName">Window class, for example "Edit" or "ComboBoxEx32".</param>
/// <param name="Id">Control identifier.</param>
/// <param name="Visible">Whether the control is shown.</param>
/// <param name="AncestorClasses">Classes of the windows between the control and the dialog, nearest first. Empty for a direct child.</param>
public sealed record DialogControl(string ClassName, int Id, bool Visible, IReadOnlyList<string> AncestorClasses);

/// <summary>The structure of a top-level window: its class and all its descendants. No titles, no texts.</summary>
public sealed record DialogSnapshot(string WindowClass, IReadOnlyList<DialogControl> Controls);

public enum DialogKind
{
    /// <summary>Not a file dialog: Enter behaves as usual.</summary>
    None,
    /// <summary>A standard Open dialog: a file may be chosen for the user.</summary>
    Open,
    /// <summary>A standard Save dialog: FolderLeap only moves to a folder and never touches the file name.</summary>
    Save,
    /// <summary>A file dialog that cannot be told apart. Treated exactly like <see cref="Save"/>.</summary>
    UncertainFileDialog,
    /// <summary>A "choose a folder" dialog. Not driven: the path is copied for the user to paste.</summary>
    FolderPicker,
}

/// <summary>What was recognized. The indexes point into <see cref="DialogSnapshot.Controls"/>; -1 when absent.</summary>
public sealed record DialogInfo(DialogKind Kind, int FileNameControl, int ConfirmButton, int AddressControl)
{
    public static DialogInfo NotADialog { get; } = new(DialogKind.None, -1, -1, -1);

    public bool IsFileDialog => Kind != DialogKind.None;
}

/// <summary>
/// Recognizes the standard Windows file dialogs from their structure alone: window classes and control
/// identifiers, never the title or any text, so the language of Windows and of the program does not matter.
/// When in doubt the answer is the cautious one: <see cref="DialogKind.Open"/> is given only to the one
/// structure known to be an Open dialog, because it is the only kind where a file name is written and confirmed.
/// </summary>
public static class DialogClassifier
{
    public const string DialogWindowClass = "#32770";

    const int LegacyFileNameEditId = 1152;      // edt1
    const int LegacyFileListId = 1120;          // lst1
    const int ModernSaveEditId = 1001;
    const int OkButtonId = 1;                   // IDOK

    // Text boxes of a file dialog that are not the file name: address bar and search box.
    static readonly string[] NotFileNameAncestors =
    [
        "Breadcrumb Parent", "Address Band Root", "SearchEditBoxWrapperClass", "Search Box", "UniversalSearchBand",
    ];

    public static DialogInfo Classify(DialogSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!Is(snapshot.WindowClass, DialogWindowClass)) return DialogInfo.NotADialog;
        var controls = snapshot.Controls;

        bool modern = false, shellView = false, legacyList = false;
        int saveEdit = -1, openEdit = -1, legacyEdit = -1, otherEdit = -1;
        for (int i = 0; i < controls.Count; i++)
        {
            var c = controls[i];
            if (Is(c.ClassName, "DUIViewWndClassName")) modern = true;
            if (Is(c.ClassName, "SHELLDLL_DefView")) shellView = true;
            if (Is(c.ClassName, "ListBox") && c.Id == LegacyFileListId && c.AncestorClasses.Count == 0) legacyList = true;
            if (!Is(c.ClassName, "Edit") || !c.Visible) continue;
            if (HasAncestor(c, NotFileNameAncestors)) continue;

            if (HasAncestor(c, "FloatNotifySink"))
            {
                // Modern Save dialog: the name box sits in a ComboBox inside a FloatNotifySink.
                if (saveEdit < 0 || c.Id == ModernSaveEditId) saveEdit = i;
            }
            else if (HasAncestor(c, "ComboBoxEx32"))
            {
                if (openEdit < 0) openEdit = i;
            }
            else if (c.AncestorClasses.Count == 0 && c.Id == LegacyFileNameEditId)
            {
                legacyEdit = i;
            }
            else if (otherEdit < 0)
            {
                otherEdit = i;
            }
        }

        int confirm = FindConfirmButton(controls);
        int address = FindAddress(controls);

        if (modern)
        {
            if (saveEdit >= 0 && openEdit < 0) return new DialogInfo(DialogKind.Save, saveEdit, confirm, address);
            if (openEdit >= 0 && saveEdit < 0) return new DialogInfo(DialogKind.Open, openEdit, confirm, address);
            if (openEdit >= 0 && saveEdit >= 0) return new DialogInfo(DialogKind.UncertainFileDialog, saveEdit, confirm, address);
            int folderEdit = legacyEdit >= 0 ? legacyEdit : otherEdit;
            return folderEdit >= 0
                ? new DialogInfo(DialogKind.FolderPicker, folderEdit, confirm, address)
                : DialogInfo.NotADialog;
        }

        // Older dialogs look the same for Open and Save: they cannot be told apart from outside.
        if (shellView || legacyList)
        {
            int name = openEdit >= 0 ? openEdit : legacyEdit;
            if (name >= 0) return new DialogInfo(DialogKind.UncertainFileDialog, name, confirm, address);
        }
        return DialogInfo.NotADialog;
    }

    static int FindConfirmButton(IReadOnlyList<DialogControl> controls)
    {
        int fallback = -1;
        for (int i = 0; i < controls.Count; i++)
        {
            var c = controls[i];
            if (!Is(c.ClassName, "Button") || c.Id != OkButtonId) continue;
            if (c.AncestorClasses.Count == 0 && c.Visible) return i;
            if (fallback < 0) fallback = i;
        }
        return fallback;
    }

    static int FindAddress(IReadOnlyList<DialogControl> controls)
    {
        for (int i = 0; i < controls.Count; i++)
            if (Is(controls[i].ClassName, "ToolbarWindow32") && HasAncestor(controls[i], "Breadcrumb Parent")) return i;
        return -1;
    }

    static bool HasAncestor(DialogControl control, params string[] classes)
    {
        foreach (var ancestor in control.AncestorClasses)
            foreach (var wanted in classes)
                if (Is(ancestor, wanted)) return true;
        return false;
    }

    static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

public static class DialogSnapshotText
{
    /// <summary>
    /// One line per control ("Edit#1148 &lt; ComboBox &lt; ComboBoxEx32"), for logs and bug reports.
    /// It contains window classes and numbers only: no titles, no file names.
    /// </summary>
    public static string Describe(DialogSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var text = new System.Text.StringBuilder();
        text.Append("window ").Append(snapshot.WindowClass).Append(", ").Append(snapshot.Controls.Count).AppendLine(" controls");
        foreach (var control in snapshot.Controls)
        {
            text.Append("  ").Append(control.ClassName).Append('#').Append(control.Id);
            if (!control.Visible) text.Append(" (hidden)");
            foreach (var ancestor in control.AncestorClasses) text.Append(" < ").Append(ancestor);
            text.AppendLine();
        }
        return text.ToString();
    }
}
