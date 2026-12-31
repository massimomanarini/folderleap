using System.Globalization;

namespace FolderLeap.Core;

/// <summary>Builds the status line of the search window and the lines of the settings. Empty when there is nothing worth saying.</summary>
public static class StatusText
{
    /// <summary>A scan that has not finished reading any folder for this long is said to be standing still.</summary>
    public static readonly TimeSpan StillAfter = TimeSpan.FromSeconds(90);

    public static string Summary(IReadOnlyList<RootStatus> statuses, DateTime utcNow, TimeZoneInfo? zone = null)
    {
        ArgumentNullException.ThrowIfNull(statuses);
        if (statuses.Count == 0) return UiText.Get("Status.NoRoots");
        var parts = new List<string>();
        foreach (var status in statuses)
        {
            string? part = Line(status, utcNow, zone ?? TimeZoneInfo.Local);
            if (part is not null) parts.Add(part);
        }
        return string.Join("   \u00B7   ", parts);
    }

    static string? Line(RootStatus status, DateTime utcNow, TimeZoneInfo zone)
    {
        string label = status.Label;
        if (!status.HasCompleteIndex && status.IndexTimeUtc is null)
        {
            // First indexing: say how far it is, and never that it is going on when it is not.
            if (status.IsScanning)
            {
                string text = UiText.Format("Status.FirstIndexing", label, Number(status.ScanEntries), Age(status.ScanElapsed));
                if (status.LastProgressUtc is DateTime progress && utcNow - progress >= StillAfter)
                    text += UiText.Format("Status.Still", Age(utcNow - progress));
                return text;
            }
            return status.State switch
            {
                RootState.Unavailable when status.EntryCount > 0 => UiText.Format("Status.FirstIndexing.Unavailable", label, Number(status.EntryCount)),
                RootState.Unavailable => UiText.Format("Status.Unavailable", label),
                RootState.NotAnswering => UiText.Format("Status.NotAnswering", label),
                RootState.Failed => UiText.Format("Status.Failed", label, Clock(status.NextCheckUtc, utcNow, zone)),
                _ => UiText.Format("Status.FirstIndexing.Waiting", label, Number(status.EntryCount)),
            };
        }
        switch (status.State)
        {
            case RootState.Unavailable when status.IndexTimeUtc is DateTime time:
                return UiText.Format("Status.UnavailableWithIndex", label, Age(utcNow - time));
            case RootState.Unavailable:
                return UiText.Format("Status.Unavailable", label);
            case RootState.DropNotConfirmed:
                return UiText.Format("Status.DropNotConfirmed", label);
            case RootState.EmptyNotAccepted:
                return UiText.Format("Status.EmptyNotAccepted", label);
            case RootState.NotAnswering:
                return UiText.Format("Status.NotAnswering", label);
            case RootState.Failed:
                return UiText.Format("Status.Failed", label, Clock(status.NextCheckUtc, utcNow, zone));
        }
        if (status.UpdateHeldBack) return UiText.Format("Status.DropNotConfirmed", label);
        if (status.FailedDirectories > 0) return UiText.Format("Status.FailedFolders", label, status.FailedDirectories);
        return null;
    }

    /// <summary>
    /// One line for the settings: how fresh the index of an archive is and when it is checked next,
    /// for example "Updated 12 min ago, next check at 14:30".
    /// </summary>
    public static string Freshness(RootStatus status, DateTime utcNow, TimeZoneInfo? zone = null)
    {
        ArgumentNullException.ThrowIfNull(status);
        zone ??= TimeZoneInfo.Local;
        if (status.IndexTimeUtc is not DateTime time || !status.HasCompleteIndex)
        {
            if (status.IsScanning) return UiText.Format("Fresh.Indexing", Number(status.ScanEntries), Age(status.ScanElapsed));
            return Line(status, utcNow, zone) is { } line ? line[(status.Label.Length + 2)..] : UiText.Get("Fresh.NotYet");
        }
        string text = UiText.Format("Fresh.Updated", Age(utcNow - time));
        if (status.IsScanning) return text + UiText.Format("Fresh.Checking", Number(status.ScanEntries), Age(status.ScanElapsed));
        if (status.NextCheckUtc is DateTime next) return text + UiText.Format("Fresh.Next", Clock(next, utcNow, zone));
        return text + UiText.Get(status.Mode == UpdateMode.Manual ? "Fresh.Manual" : "Fresh.NoneYet");
    }

    public static string Age(TimeSpan age)
    {
        if (age < TimeSpan.FromMinutes(1)) return UiText.Get("Age.LessThanMinute");
        if (age < TimeSpan.FromHours(1)) return UiText.Format("Age.Minutes", (int)age.TotalMinutes);
        if (age < TimeSpan.FromDays(2)) return UiText.Format("Age.Hours", (int)age.TotalHours);
        return UiText.Format("Age.Days", (int)age.TotalDays);
    }

    /// <summary>A moment as the user would say it: "now", "at 14:30", "tomorrow at 13:00", "on 3 Jan at 13:00".</summary>
    public static string Clock(DateTime? utc, DateTime utcNow, TimeZoneInfo? zone = null)
    {
        if (utc is not DateTime moment || moment <= utcNow + TimeSpan.FromSeconds(30)) return UiText.Get("Clock.Now");
        zone ??= TimeZoneInfo.Local;
        DateTime local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(moment, DateTimeKind.Utc), zone);
        DateTime today = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), zone).Date;
        string time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (local.Date == today) return UiText.Format("Clock.At", time);
        if (local.Date == today.AddDays(1)) return UiText.Format("Clock.Tomorrow", time);
        return UiText.Format("Clock.Date", local.ToString("d MMM", UiText.Culture), time);
    }

    public static string Number(int value) => value.ToString("N0", UiText.Culture);

    /// <summary>Name of an update mode, as shown in the settings.</summary>
    public static string ModeName(UpdateMode mode) => UiText.Get("Mode." + mode);

    /// <summary>One plain line that says what an update mode does.</summary>
    public static string ModeHelp(UpdateMode mode) => UiText.Get("Mode." + mode + ".Help");

    /// <summary>Messages for the problem codes of <see cref="AppConfig.Validate"/>, without repetitions.</summary>
    public static List<string> Problems(IEnumerable<string> codes)
    {
        ArgumentNullException.ThrowIfNull(codes);
        var messages = new List<string>();
        foreach (var code in codes)
        {
            int colon = code.IndexOf(':');
            string message = UiText.Get("Problem." + (colon < 0 ? code : code[..colon]));
            if (!messages.Contains(message)) messages.Add(message);
        }
        return messages;
    }
}
