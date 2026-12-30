namespace FolderLeap.Core;

/// <summary>What is known about a confirm after asking for it.</summary>
public enum ConfirmResult
{
    /// <summary>The dialog handled the confirm and gave control back: whatever it did with the name box, it has done.</summary>
    Processed,
    /// <summary>The confirm certainly did not reach the dialog (window gone, or Windows refused it).</summary>
    NotDelivered,
    /// <summary>
    /// No answer in time. The confirm may be running right now, or may still be waiting and run later:
    /// from here on the dialog can act on whatever is in the name box at any moment.
    /// </summary>
    Unknown,
}

/// <summary>
/// The few things FolderLeap does to another program's dialog. Every call may fail: the dialog can be
/// closed at any moment, its program can be busy, or Windows can refuse (a program run as administrator).
/// </summary>
public interface IDialogChannel
{
    /// <summary>The dialog window still exists.</summary>
    bool Exists { get; }

    /// <summary>The dialog accepts input. It does not while it shows a message box of its own.</summary>
    bool Enabled { get; }

    /// <summary>Text of the file name box; null when it cannot be read.</summary>
    string? ReadName();

    bool WriteName(string text);

    /// <summary>Text of the address bar; null when there is none or it cannot be read.</summary>
    string? ReadAddress();

    /// <summary>
    /// Presses the dialog's own confirm button (Open or Save) and waits until the dialog has handled it,
    /// at most <paramref name="timeoutMilliseconds"/>. The wait is what makes the answer trustworthy:
    /// see <see cref="ConfirmResult"/>.
    /// </summary>
    ConfirmResult Confirm(int timeoutMilliseconds);

    void Wait(int milliseconds);
}

public enum DialogOutcome
{
    /// <summary>The dialog shows the folder (checked on its address bar) and the file name is as before.</summary>
    Navigated,
    /// <summary>The dialog took the folder, but where it went could not be checked. The file name is as before.</summary>
    NavigatedUnverified,
    /// <summary>The Open dialog accepted the file and closed.</summary>
    FileChosen,
    /// <summary>Nothing was written: the dialog is gone, busy, or out of reach.</summary>
    CannotReach,
    /// <summary>The dialog did not take the path. The file name box was put back as it was.</summary>
    NotAccepted,
    /// <summary>The dialog answered with a message of its own, which is now on screen. The file name box was put back as it was.</summary>
    DialogShowsMessage,
    /// <summary>The dialog closed when it should only have changed folder.</summary>
    ClosedUnexpectedly,
    /// <summary>The file name box could not be put back as it was. The user must check it.</summary>
    NameNotRestored,
    /// <summary>
    /// The dialog did not answer the confirm in time. The name box was deliberately left holding what
    /// FolderLeap wrote (a folder path, or in an Open dialog the chosen file), because a confirm may still
    /// arrive: the user must look at the dialog and at the name box.
    /// </summary>
    NoAnswer,
}

public sealed record DialogRunResult(DialogOutcome Outcome)
{
    public bool Succeeded => Outcome is DialogOutcome.Navigated or DialogOutcome.NavigatedUnverified or DialogOutcome.FileChosen;
}

/// <summary>
/// Carries out a <see cref="DialogPlan"/> on an OPEN dialog, through its name box and its confirm button.
/// It refuses any other kind of dialog: see <see cref="AddressBarOperator"/> for Save dialogs.
///
/// THE RULE THIS CLASS EXISTS FOR: a real file name is never in the name box while a confirm issued by
/// FolderLeap may still be pending. A Save dialog acts on whatever the box holds at the moment it handles
/// the confirm; if the proposed name were put back too early, FolderLeap would have pressed "Save".
/// So, in order:
///  1. If the dialog already shows the wanted folder, nothing is written and nothing is confirmed.
///  2. Before a confirm, the box holds only a folder path ending in a backslash, which can only navigate.
///  3. The original text is put back only after <see cref="ConfirmResult.Processed"/>: the dialog has
///     finished handling the confirm, so nothing of ours is pending any more.
///  4. With any other answer the box is left as it is, the folder path included, and the user is told.
///     No later sign is trusted instead: the address bar changing or the box changing could also be the
///     user's own doing while the confirm is still waiting.
/// </summary>
public static class DialogOperator
{
    public const int StepMilliseconds = 50;

    /// <summary>How long to wait for the dialog to handle the confirm. Long, because giving up costs the user a retype.</summary>
    public const int ConfirmTimeoutMilliseconds = 20000;

    /// <summary>How long to watch the address bar for the new folder. Only decides "verified" or "unverified".</summary>
    public const int VerifyTimeoutMilliseconds = 3000;

    public const int SettleMilliseconds = 250;

    /// <summary>How long an Open dialog may take to disappear after it accepted a file.</summary>
    public const int CloseTimeoutMilliseconds = 2000;

    public static DialogRunResult Run(IDialogChannel channel, DialogPlan plan)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(plan);
        // This procedure ends by pressing the dialog's confirm button. In a Save dialog that button saves,
        // so the procedure refuses to start for anything that is not an Open dialog, whatever the plan says.
        if (plan.Kind != DialogKind.Open)
            throw new ArgumentException("The name box and the confirm button are used on Open dialogs only.", nameof(plan));
        if (!plan.UsesConfirm || plan.Text is null)
            throw new ArgumentException("Only navigation and file choice are carried out through the name box.", nameof(plan));

        if (!channel.Exists || !channel.Enabled) return Result(DialogOutcome.CannotReach);

        // Rule 1: already there. Typing and confirming would at best do nothing.
        if (plan.Action == EnterAction.NavigateDialog && plan.Folder is not null
            && DialogPlanner.AddressShows(channel.ReadAddress(), plan.Folder))
            return Result(DialogOutcome.Navigated);

        string? original = channel.ReadName();
        if (original is null) return Result(DialogOutcome.CannotReach);        // nothing has been changed yet

        // No confirm has been issued yet: putting the original back is safe on every path up to Confirm.
        if (!channel.WriteName(plan.Text) || channel.ReadName() != plan.Text)
            return Result(Restore(channel, original) ? DialogOutcome.NotAccepted : DialogOutcome.NameNotRestored);

        switch (channel.Confirm(ConfirmTimeoutMilliseconds))
        {
            case ConfirmResult.Processed:
                break;
            case ConfirmResult.NotDelivered:
                // Certainly not pending: safe to put the original back.
                if (!channel.Exists) return Result(DialogOutcome.CannotReach);
                return Result(Restore(channel, original) ? DialogOutcome.NotAccepted : DialogOutcome.NameNotRestored);
            default:
                // Rule 4. The box keeps what we wrote; nothing else is written from here on.
                return Result(DialogOutcome.NoAnswer);
        }

        // Rule 3 applies from here: the confirm has been handled, nothing of ours is pending.
        return plan.Action == EnterAction.ChooseFileInDialog
            ? AfterFileConfirmed(channel, plan, original)
            : AfterNavigationConfirmed(channel, plan, original);
    }

    static DialogRunResult AfterFileConfirmed(IDialogChannel channel, DialogPlan plan, string original)
    {
        for (int waited = 0; waited < CloseTimeoutMilliseconds && channel.Exists; waited += StepMilliseconds)
        {
            if (!channel.Enabled) break;
            channel.Wait(StepMilliseconds);
        }
        if (!channel.Exists) return Result(DialogOutcome.FileChosen);
        if (!channel.Enabled) return Result(DialogOutcome.DialogShowsMessage);     // an Open dialog: its box holds no name to protect

        // Still open: the file was not taken. Leave no trace of it in the name box.
        if (channel.ReadName() == plan.Text) Restore(channel, original);
        return Result(DialogOutcome.NotAccepted);
    }

    static DialogRunResult AfterNavigationConfirmed(IDialogChannel channel, DialogPlan plan, string original)
    {
        if (!channel.Exists) return Result(DialogOutcome.ClosedUnexpectedly);
        if (!channel.Enabled)
        {
            // The dialog answered with its own message ("path does not exist"), which stays for the user.
            return Result(Restore(channel, original) ? DialogOutcome.DialogShowsMessage : DialogOutcome.NameNotRestored);
        }

        bool nameOk = Restore(channel, original);

        // The folder may still be loading. Watching the address bar decides only how the result is described.
        bool verified = false;
        for (int waited = 0; waited < VerifyTimeoutMilliseconds; waited += StepMilliseconds)
        {
            if (!channel.Exists) return Result(DialogOutcome.ClosedUnexpectedly);
            string? address = channel.ReadAddress();
            if (address is null) break;                                             // no address bar: nothing to watch
            if (plan.Folder is not null && DialogPlanner.AddressShows(address, plan.Folder)) { verified = true; break; }
            channel.Wait(StepMilliseconds);
        }

        // Dialogs rewrite the name box while they finish loading a folder: wait a moment and look again.
        channel.Wait(SettleMilliseconds);
        if (!channel.Exists) return Result(DialogOutcome.ClosedUnexpectedly);
        if (channel.ReadName() != original) nameOk = Restore(channel, original);

        if (!nameOk) return Result(DialogOutcome.NameNotRestored);
        return Result(verified ? DialogOutcome.Navigated : DialogOutcome.NavigatedUnverified);
    }

    /// <summary>Puts the original text back and checks that it is really there.</summary>
    static bool Restore(IDialogChannel channel, string original)
    {
        if (!channel.Exists) return false;
        if (channel.ReadName() == original) return true;
        return channel.WriteName(original) && channel.ReadName() == original;
    }

    static DialogRunResult Result(DialogOutcome outcome) => new(outcome);
}
