namespace FolderLeap.Core;

/// <summary>Builds the status line of the search window. Empty when there is nothing worth saying.</summary>
public static class StatusText
{
    public static string Summary(IReadOnlyList<RootStatus> statuses, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(statuses);
        if (statuses.Count == 0) return UiText.Get("Status.NoRoots");
        var parts = new List<string>();
        foreach (var status in statuses)
        {
            switch (status.State)
            {
                case RootState.Unavailable when status.IndexTimeUtc is DateTime time:
                    parts.Add(UiText.Format("Status.UnavailableWithIndex", status.Label, Age(utcNow - time)));
                    break;
                case RootState.Unavailable:
                    parts.Add(UiText.Format("Status.Unavailable", status.Label));
                    break;
                case RootState.DropNotConfirmed:
                    parts.Add(UiText.Format("Status.DropNotConfirmed", status.Label));
                    break;
                case RootState.EmptyNotAccepted:
                    parts.Add(UiText.Format("Status.EmptyNotAccepted", status.Label));
                    break;
                case RootState.NotScannedYet:
                    parts.Add(UiText.Format("Status.FirstScan", status.Label));
                    break;
                case RootState.UpToDate when status.FailedDirectories > 0:
                    parts.Add(UiText.Format("Status.FailedFolders", status.Label, status.FailedDirectories));
                    break;
            }
        }
        return string.Join("   \u00B7   ", parts);
    }

    public static string Age(TimeSpan age)
    {
        if (age < TimeSpan.FromMinutes(1)) return UiText.Get("Age.LessThanMinute");
        if (age < TimeSpan.FromHours(1)) return UiText.Format("Age.Minutes", (int)age.TotalMinutes);
        if (age < TimeSpan.FromDays(2)) return UiText.Format("Age.Hours", (int)age.TotalHours);
        return UiText.Format("Age.Days", (int)age.TotalDays);
    }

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
