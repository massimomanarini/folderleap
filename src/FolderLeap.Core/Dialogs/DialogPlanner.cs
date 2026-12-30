namespace FolderLeap.Core;

public enum EnterAction
{
    /// <summary>No file dialog involved: open the folder in Explorer or the file with its program.</summary>
    OpenNormally,
    /// <summary>Open dialog only: write the folder in the name box and confirm. The name box ends as it was found.</summary>
    NavigateDialog,
    /// <summary>Open dialog only: write the full path of the file and confirm.</summary>
    ChooseFileInDialog,
    /// <summary>
    /// Move the dialog to a folder through its address bar. The file name box is not written and the
    /// confirm button is not pressed: this is the only way a Save dialog is ever driven.
    /// </summary>
    NavigateByAddressBar,
    /// <summary>Do not drive the dialog: copy the path so the user can paste it.</summary>
    CopyPath,
}

/// <summary>What Enter does for one result when a given kind of dialog was in front.</summary>
/// <param name="Kind">The kind of dialog the plan was made for. The procedures check it before acting.</param>
/// <param name="Text">Text to put in the file name box; null when nothing is written there.</param>
/// <param name="Folder">The folder the dialog should show afterwards (no trailing separator), or the path to copy.</param>
public sealed record DialogPlan(DialogKind Kind, EnterAction Action, string? Text, string? Folder)
{
    /// <summary>
    /// True for the two actions that end with the dialog's own confirm button. They exist for an Open
    /// dialog and for nothing else: in a Save dialog that button saves.
    /// </summary>
    public bool UsesConfirm => Action is EnterAction.NavigateDialog or EnterAction.ChooseFileInDialog;
}

/// <summary>
/// The rules of section 6.3 of the specification. Paths are Windows paths and are handled as text,
/// so the rules behave the same on any platform the tests run on.
/// </summary>
public static class DialogPlanner
{
    /// <summary>Longest text a file dialog accepts in its name box (MAX_PATH - 1).</summary>
    public const int MaxDialogPathLength = 259;

    /// <summary>
    /// The one place where it is decided what Enter does.
    ///
    /// | dialog           | folder                       | file                              |
    /// | Open             | name box + confirm           | full path in the name box + confirm |
    /// | Save             | address bar                  | address bar, to the file's folder |
    /// | uncertain, picker| path copied                  | folder path copied                |
    ///
    /// The confirm button is in the plan only when the dialog is an Open dialog. On a real Windows 11 the
    /// modern Save dialog, given a folder in its name box and a confirm, saved with the proposed name in the
    /// folder it was in: for a Save dialog that route does not exist here.
    /// </summary>
    public static DialogPlan Plan(DialogKind kind, bool itemIsDirectory, string fullPath)
    {
        ArgumentNullException.ThrowIfNull(fullPath);
        if (kind == DialogKind.None) return new DialogPlan(kind, EnterAction.OpenNormally, null, null);

        string folder = itemIsDirectory ? TrimSeparator(fullPath) : ParentOf(fullPath);
        if (!IsSafeForDialog(fullPath) || !IsSafeForDialog(folder))
            return new DialogPlan(kind, EnterAction.CopyPath, null, folder);

        switch (kind)
        {
            case DialogKind.Open:
                return itemIsDirectory
                    ? new DialogPlan(kind, EnterAction.NavigateDialog, FolderText(folder), folder)
                    : new DialogPlan(kind, EnterAction.ChooseFileInDialog, fullPath, folder);
            case DialogKind.Save:
                return new DialogPlan(kind, EnterAction.NavigateByAddressBar, null, folder);
            default:
                // Old-style dialogs (Open and Save look the same, and have no address bar) and folder pickers.
                return new DialogPlan(kind, EnterAction.CopyPath, null, folder);
        }
    }

    /// <summary>
    /// In the name box a folder is always written with a trailing backslash, so that it can only be read
    /// as a folder.
    /// </summary>
    public static string FolderText(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return folder.EndsWith('\\') ? folder : folder + "\\";
    }

    /// <summary>The folder that contains a file, as text. A drive root keeps its backslash.</summary>
    public static string ParentOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string trimmed = TrimSeparator(path);
        int cut = trimmed.LastIndexOf('\\');
        if (cut < 0) return trimmed;
        string parent = trimmed[..cut];
        if (parent.Length == 2 && parent[1] == ':') return parent + "\\";          // C:\file -> C:\
        if (parent.StartsWith(@"\\", StringComparison.Ordinal) && parent.IndexOf('\\', 2) < 0) return trimmed;   // \\server\share has no parent
        return parent.Length == 0 ? trimmed : parent;
    }

    /// <summary>
    /// Only absolute paths without characters that a file dialog reads as commands: wildcards turn the text
    /// into a filter, quotes into a list of files. Too long a path is not typed either.
    /// </summary>
    public static bool IsSafeForDialog(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > MaxDialogPathLength) return false;
        bool drive = path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\';
        bool unc = path.Length >= 5 && path.StartsWith(@"\\", StringComparison.Ordinal) && path[2] != '\\' && path[2] != '?' && path[2] != '.';
        if (!drive && !unc) return false;
        for (int i = 0; i < path.Length; i++)
        {
            char c = path[i];
            if (c < ' ' || c is '*' or '?' or '"' or '<' or '>' or '|' or '/') return false;
            if (c == ':' && i != 1) return false;
        }
        return true;
    }

    /// <summary>
    /// True when the address bar of a dialog shows <paramref name="folder"/>. The bar's text is the path
    /// after a label in the language of Windows ("Address: C:\Data"), so only the end is compared.
    /// </summary>
    public static bool AddressShows(string? addressText, string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (string.IsNullOrWhiteSpace(addressText)) return false;
        string shown = addressText.Trim().TrimEnd('\\');
        string wanted = folder.TrimEnd('\\');
        if (wanted.Length == 0 || !shown.EndsWith(wanted, StringComparison.OrdinalIgnoreCase)) return false;
        int before = shown.Length - wanted.Length - 1;
        return before < 0 || shown[before] == ' ' || shown[before] == ':';
    }

    /// <summary>Key of the line that tells the user what Enter will do. It follows <see cref="Plan"/>.</summary>
    public static string HintKey(DialogKind kind, bool itemIsDirectory) => kind switch
    {
        DialogKind.Open => itemIsDirectory ? "Hint.Dialog.Open.Folder" : "Hint.Dialog.Open.File",
        DialogKind.Save => itemIsDirectory ? "Hint.Dialog.Save.Folder" : "Hint.Dialog.Save.File",
        DialogKind.UncertainFileDialog => "Hint.Dialog.Save.Copy",
        DialogKind.FolderPicker => "Hint.Dialog.Picker",
        _ => "Search.Hint",
    };

    static string TrimSeparator(string path)
    {
        // "C:\" stays as it is: without the backslash it would mean "the current folder of drive C".
        if (path.Length == 3 && path[1] == ':' && path[2] == '\\') return path;
        return path.Length > 1 && path.EndsWith('\\') ? path.TrimEnd('\\') : path;
    }
}
