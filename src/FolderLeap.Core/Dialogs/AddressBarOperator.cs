namespace FolderLeap.Core;

/// <summary>
/// What FolderLeap may do to the address bar of another program's file dialog.
/// Nothing here touches the file name box or the dialog's confirm button.
/// </summary>
public interface IAddressBarChannel
{
    bool Exists { get; }

    /// <summary>The dialog accepts input. It does not while it shows a message box of its own.</summary>
    bool Enabled { get; }

    /// <summary>Text of the file name box, read only to check afterwards that it did not change; null when unreadable.</summary>
    string? ReadName();

    /// <summary>What the address bar shows as the current folder; null when unreadable.</summary>
    string? ReadAddress();

    /// <summary>Asks the address bar to become a text box. False when the request could not even be made.</summary>
    bool Activate();

    /// <summary>The address text box exists, is visible and is ready to take text.</summary>
    bool AddressBoxReady();

    string? ReadAddressBox();

    bool WriteAddressBox(string text);

    /// <summary>
    /// Enter in the address text box, and nowhere else. False when the conditions for doing it safely
    /// do not hold (for example the keyboard focus is somewhere else): then nothing was pressed.
    /// </summary>
    bool PressEnterInAddressBox();

    /// <summary>Leaves the address text box without navigating.</summary>
    void CancelAddressBox();

    void Wait(int milliseconds);
}

/// <summary>
/// Moves a file dialog to a folder through its address bar: the way that cannot save.
///
/// The file name box is never written and the confirm button is never pressed, so whatever name the
/// dialog proposes, or the user typed, is not part of the operation at all. The worst outcome is that
/// the dialog does not move. On a real Windows 11 writing the folder into the name box made the modern
/// Save dialog confirm the save; this way was then checked on real dialogs (see docs/compatibility.md).
/// </summary>
public static class AddressBarOperator
{
    public const int StepMilliseconds = 50;
    public const int ActivationTimeoutMilliseconds = 1500;
    public const int NavigationTimeoutMilliseconds = 4000;
    public const int SettleMilliseconds = 250;

    /// <summary>Carries out a plan made by <see cref="DialogPlanner.Plan"/> for the address bar.</summary>
    public static DialogRunResult Run(IAddressBarChannel channel, DialogPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Action != EnterAction.NavigateByAddressBar || plan.Folder is null)
            throw new ArgumentException("Not a plan for the address bar.", nameof(plan));
        return Run(channel, plan.Folder);
    }

    public static DialogRunResult Run(IAddressBarChannel channel, string folder)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentException.ThrowIfNullOrEmpty(folder);
        if (!DialogPlanner.IsSafeForDialog(folder)) throw new ArgumentException("Not a path that may be typed into a dialog.", nameof(folder));

        if (!channel.Exists || !channel.Enabled) return Result(DialogOutcome.CannotReach);
        if (DialogPlanner.AddressShows(channel.ReadAddress(), folder)) return Result(DialogOutcome.Navigated);    // already there

        string? nameBefore = channel.ReadName();
        if (nameBefore is null) return Result(DialogOutcome.CannotReach);       // cannot check the name afterwards: do not start

        if (!channel.Activate()) return Result(DialogOutcome.NotAccepted);
        bool ready = false;
        for (int waited = 0; waited < ActivationTimeoutMilliseconds && !ready; waited += StepMilliseconds)
        {
            if (!channel.Exists) return Result(DialogOutcome.ClosedUnexpectedly);
            ready = channel.AddressBoxReady();
            if (!ready) channel.Wait(StepMilliseconds);
        }
        if (!ready) return Finish(channel, nameBefore, DialogOutcome.NotAccepted);

        if (!channel.WriteAddressBox(folder) || channel.ReadAddressBox() != folder)
        {
            channel.CancelAddressBox();
            return Finish(channel, nameBefore, DialogOutcome.NotAccepted);
        }
        if (!channel.PressEnterInAddressBox())
        {
            channel.CancelAddressBox();
            return Finish(channel, nameBefore, DialogOutcome.NotAccepted);
        }

        bool shown = false;
        for (int waited = 0; waited < NavigationTimeoutMilliseconds && !shown; waited += StepMilliseconds)
        {
            if (!channel.Exists) return Result(DialogOutcome.ClosedUnexpectedly);
            if (!channel.Enabled) return Result(DialogOutcome.DialogShowsMessage);
            shown = DialogPlanner.AddressShows(channel.ReadAddress(), folder);
            if (!shown) channel.Wait(StepMilliseconds);
        }
        if (!shown)
        {
            // Enter was pressed but the bar does not show the folder: leave the text box, and say it did not work.
            if (channel.AddressBoxReady()) channel.CancelAddressBox();
            return Finish(channel, nameBefore, DialogOutcome.NotAccepted);
        }
        channel.Wait(SettleMilliseconds);
        return Finish(channel, nameBefore, DialogOutcome.Navigated);
    }

    /// <summary>
    /// The name box was never written by this class. If it nevertheless differs from before, the caller
    /// must know; it is not "repaired", because writing into it is exactly what this route avoids.
    /// </summary>
    static DialogRunResult Finish(IAddressBarChannel channel, string nameBefore, DialogOutcome outcome)
    {
        if (!channel.Exists) return Result(DialogOutcome.ClosedUnexpectedly);
        string? nameNow = channel.ReadName();
        if (nameNow is not null && nameNow != nameBefore) return Result(DialogOutcome.NameNotRestored);
        return Result(outcome);
    }

    static DialogRunResult Result(DialogOutcome outcome) => new(outcome);
}
