namespace FolderLeap.Core;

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

    /// <summary>Presses the dialog's own confirm button (Open or Save).</summary>
    bool Confirm();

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
    /// <summary>The dialog answered with a message of its own, which is now on screen.</summary>
    DialogShowsMessage,
    /// <summary>The dialog closed when it should only have changed folder.</summary>
    ClosedUnexpectedly,
    /// <summary>The folder changed, but the file name box could not be put back as it was. The user must check it.</summary>
    NameNotRestored,
}

public sealed record DialogRunResult(DialogOutcome Outcome)
{
    public bool Succeeded => Outcome is DialogOutcome.Navigated or DialogOutcome.NavigatedUnverified or DialogOutcome.FileChosen;
}

/// <summary>
/// Carries out a <see cref="DialogPlan"/> on a dialog. The one promise it keeps above all others:
/// after a navigation the file name box holds exactly what it held before, or the caller is told it does not.
/// </summary>
public static class DialogOperator
{
    public const int StepMilliseconds = 50;
    public const int NavigationTimeoutMilliseconds = 3000;
    public const int SettleMilliseconds = 250;

    public static DialogRunResult Run(IDialogChannel channel, DialogPlan plan)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Action is not (EnterAction.NavigateDialog or EnterAction.ChooseFileInDialog) || plan.Text is null)
            throw new ArgumentException("Only navigation and file choice are carried out on a dialog.", nameof(plan));

        if (!channel.Exists || !channel.Enabled) return new DialogRunResult(DialogOutcome.CannotReach);
        string? original = channel.ReadName();
        if (original is null) return new DialogRunResult(DialogOutcome.CannotReach);      // nothing has been changed yet

        if (!channel.WriteName(plan.Text) || channel.ReadName() != plan.Text)
        {
            Restore(channel, original);
            return new DialogRunResult(DialogOutcome.NotAccepted);
        }
        if (!channel.Confirm())
        {
            return new DialogRunResult(Restore(channel, original) ? DialogOutcome.NotAccepted : DialogOutcome.NameNotRestored);
        }

        return plan.Action == EnterAction.ChooseFileInDialog
            ? AfterChoosingFile(channel, plan, original)
            : AfterNavigating(channel, plan, original);
    }

    static DialogRunResult AfterChoosingFile(IDialogChannel channel, DialogPlan plan, string original)
    {
        for (int waited = 0; waited < NavigationTimeoutMilliseconds; waited += StepMilliseconds)
        {
            if (!channel.Exists) return new DialogRunResult(DialogOutcome.FileChosen);
            if (!channel.Enabled) return new DialogRunResult(DialogOutcome.DialogShowsMessage);
            channel.Wait(StepMilliseconds);
        }
        if (!channel.Exists) return new DialogRunResult(DialogOutcome.FileChosen);
        // Still open: the file was not taken. Leave no trace of it in the name box.
        if (channel.ReadName() == plan.Text) Restore(channel, original);
        return new DialogRunResult(DialogOutcome.NotAccepted);
    }

    static DialogRunResult AfterNavigating(IDialogChannel channel, DialogPlan plan, string original)
    {
        bool verified = false, consumed = false;
        int settled = 0;
        for (int waited = 0; waited < NavigationTimeoutMilliseconds; waited += StepMilliseconds)
        {
            if (!channel.Exists) return new DialogRunResult(DialogOutcome.ClosedUnexpectedly);
            if (!channel.Enabled)
            {
                // The dialog is showing its own message ("path does not exist"). Put the name back underneath it.
                Restore(channel, original);
                return new DialogRunResult(DialogOutcome.DialogShowsMessage);
            }
            if (plan.Folder is not null && DialogPlanner.AddressShows(channel.ReadAddress(), plan.Folder))
            {
                verified = true;
                break;
            }
            // Without a readable address bar the only sign is that the dialog took the text out of the box.
            if (channel.ReadName() != plan.Text) consumed = true;
            if (consumed && (settled += StepMilliseconds) >= SettleMilliseconds) break;
            channel.Wait(StepMilliseconds);
        }

        // Dialogs rewrite the name box while they finish loading a folder: restore, wait, and look again.
        bool nameOk = Restore(channel, original);
        channel.Wait(SettleMilliseconds);
        if (!channel.Exists) return new DialogRunResult(DialogOutcome.ClosedUnexpectedly);
        if (channel.ReadName() != original) nameOk = Restore(channel, original);

        if (!nameOk) return new DialogRunResult(DialogOutcome.NameNotRestored);
        if (verified) return new DialogRunResult(DialogOutcome.Navigated);
        return new DialogRunResult(consumed ? DialogOutcome.NavigatedUnverified : DialogOutcome.NotAccepted);
    }

    /// <summary>Puts the original text back and checks that it is really there.</summary>
    static bool Restore(IDialogChannel channel, string original)
    {
        if (!channel.Exists) return false;
        if (channel.ReadName() == original) return true;
        return channel.WriteName(original) && channel.ReadName() == original;
    }
}
