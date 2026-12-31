namespace FolderLeap.Core;

/// <summary>
/// When things happen: every decision about time is here, as plain functions of the clock, so that the
/// tests can check them without waiting.
/// </summary>
public sealed class IndexServiceOptions
{
    /// <summary>Shortest time between two periodic scans of a root.</summary>
    public TimeSpan MinScanInterval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Automatic mode: the interval is at least this many times the duration of the last scan
    /// (20 = about 5% of the time). The same factor limits the updates of single folders.
    /// </summary>
    public int IntervalFactor { get; set; } = 20;

    /// <summary>Frequent mode: 3 = a scan takes up to about a quarter of the time.</summary>
    public int FrequentFactor { get; set; } = 3;

    /// <summary>File system notifications are collected for this long before the folders are read.</summary>
    public TimeSpan WatcherDebounce { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// While nobody is looking (<see cref="IndexService.SetAttention"/>), the folders reported as changed
    /// are only collected, and read this long after the first of them: one reading every few minutes
    /// instead of one every few seconds.
    /// </summary>
    public TimeSpan RestingDelay { get; set; } = TimeSpan.FromMinutes(3);

    /// <summary>
    /// A complete scan asked for by notifications never begins sooner than this after the previous one
    /// ended, and never sooner than the factor of the mode times the duration of that scan.
    /// </summary>
    public TimeSpan WatcherMinGap { get; set; } = TimeSpan.FromSeconds(10);

    public bool UseWatchers { get; set; } = true;

    /// <summary>
    /// Automatic mode, where change notifications can be trusted (<see cref="NotificationTrust"/>): the
    /// complete scan is only a safety check, and comes this often, never more often than the usual budget.
    /// Six hours: a working day gets one or two checks, and a scan of half a minute is then about one
    /// part in seven hundred of the time instead of one in twenty.
    /// </summary>
    public TimeSpan TrustedScanInterval { get; set; } = TimeSpan.FromHours(6);

    /// <summary>
    /// Automatic mode: the scan at program start, for an archive that already has an index, waits this
    /// long. The saved index answers at once; the PC is busy starting, and reading a whole disk then
    /// would be felt.
    /// </summary>
    public TimeSpan AutomaticStartDelay { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>The folders of the first results are read again this long after the last search.</summary>
    public TimeSpan FreshenDelay { get; set; } = TimeSpan.FromMilliseconds(400);

    /// <summary>A folder read for a search is not read again for another search before this time.</summary>
    public TimeSpan FreshenMemory { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>For each search, how many known folders inside the first results are read as well.</summary>
    public int FreshenSubfolders { get; set; } = 30;

    /// <summary>After the program starts, a daily scan that was missed waits this long: the PC is busy starting.</summary>
    public TimeSpan StartupDelay { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>An archive that stopped answering is tried again after this time.</summary>
    public TimeSpan NotAnsweringRetry { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Folders waiting to be read again for one archive; beyond this a complete scan is asked instead.</summary>
    public int MaxWaitingFolders { get; set; } = 5000;

    public int Factor(UpdateMode mode) => Math.Max(1, mode == UpdateMode.Frequent ? FrequentFactor : IntervalFactor);

    /// <summary>Time to wait after a scan before the next periodic one (automatic and frequent modes).</summary>
    public TimeSpan PeriodicInterval(TimeSpan lastScanDuration, UpdateMode mode = UpdateMode.Automatic, bool trusted = false)
    {
        var usual = Longest(MinScanInterval, Budget(lastScanDuration, Factor(mode)));
        return trusted && mode == UpdateMode.Automatic ? Longest(usual, TrustedScanInterval) : usual;
    }

    /// <summary>
    /// Shortest time between the end of a scan and the start of one asked for by notifications.
    /// It follows the same budget as periodic scans: on a root where something always changes,
    /// scanning still takes at most one part in the factor of the mode.
    /// </summary>
    public TimeSpan NotificationGap(TimeSpan lastScanDuration, UpdateMode mode = UpdateMode.Automatic) =>
        Longest(WatcherMinGap, Budget(lastScanDuration, Factor(mode)));

    /// <summary>Shortest time between the end of an update of single folders and the start of the next.</summary>
    public TimeSpan FolderUpdateGap(TimeSpan lastUpdateDuration, UpdateMode mode = UpdateMode.Automatic) =>
        Budget(lastUpdateDuration, Factor(mode));

    /// <summary>Wait before trying again after a scan ended with an unexpected error: 1, 2, 4... minutes, at most an hour.</summary>
    public static TimeSpan FailureRetry(int failuresInARow) =>
        TimeSpan.FromMinutes(Math.Min(60, Math.Pow(2, Math.Clamp(failuresInARow - 1, 0, 6))));

    static TimeSpan Budget(TimeSpan duration, int factor) => duration <= TimeSpan.Zero ? TimeSpan.Zero : duration * factor;

    static TimeSpan Longest(TimeSpan a, TimeSpan b) => a > b ? a : b;
}

/// <summary>What the schedule needs to know about one archive.</summary>
/// <param name="LastAttemptEndUtc">When the last scan ended, whatever its outcome; null when none ran in this session.</param>
/// <param name="AtProgramStart">True until the first scan of this session has been started, for archives that were there when the program started.</param>
/// <param name="ScanWanted">Something may have changed without being seen: notifications were lost, or an update was held back.</param>
public sealed record ScheduleInput(
    UpdateMode Mode,
    TimeOnly DailyTime,
    RootState State,
    bool HasCompleteIndex,
    DateTime? IndexTimeUtc,
    TimeSpan LastScanDuration,
    DateTime? LastAttemptEndUtc,
    int FailuresInARow,
    bool AtProgramStart,
    bool ScanWanted,
    DateTime ServiceStartUtc)
{
    /// <summary>Change notifications can be trusted for this archive: see <see cref="NotificationTrust"/>.</summary>
    public bool Trusted { get; init; }
}

/// <summary>
/// Whether the change notifications of an archive can be relied on, so that the complete scan can be
/// rare. Decided on facts about the drive, not on the kind written in the configuration (a cloud drive
/// with a letter looks local there):
/// a fixed drive with NTFS or ReFS is trusted, also for the folders a cloud program mirrors on it, which
/// are real local files; any other file system (a cloud drive in streaming is one), network and removable
/// drives are not. And only while nothing was lost: notifications on, and no complete scan wanted because
/// some were lost, too many folders were waiting, or an update of single folders did not go through.
/// Without an answer about the drive, not trusted: the schedule is the one of version 0.1.1.
/// </summary>
public static class NotificationTrust
{
    /// <param name="notifications">"on", "off" or the error that prevents notifications.</param>
    /// <returns>Whether to trust, and a reason without any name or path, for the diagnostics.</returns>
    public static (bool Trusted, string Reason) Evaluate(VolumeFacts? volume, string notifications, bool scanWanted)
    {
        if (volume is null) return (false, "the kind of drive is not known yet");
        bool goodFormat = volume.Format.Equals("NTFS", StringComparison.OrdinalIgnoreCase) || volume.Format.Equals("ReFS", StringComparison.OrdinalIgnoreCase);
        string drive = $"{volume.DriveType.ToLowerInvariant()} drive, {(volume.Format.Length == 0 ? "file system unknown" : volume.Format)}";
        if (!volume.DriveType.Equals("Fixed", StringComparison.OrdinalIgnoreCase) || !goodFormat) return (false, drive);
        if (notifications != "on") return (false, $"{drive}, but notifications are {(notifications.Length == 0 ? "off" : notifications)}");
        if (scanWanted) return (false, $"{drive}, but something may have been missed: a complete scan is due");
        return (true, drive);
    }
}

public static class UpdateSchedule
{
    /// <summary>
    /// When the next complete scan of an archive should start: a time in the past means now, null means
    /// never by itself.
    ///
    /// The first indexing is automatic in every mode, and is tried again until it is complete.
    /// Then: automatic and frequent scan when the program starts and at intervals tied to the duration
    /// of the last scan; daily scans once a day at the chosen time, or as soon as possible when that time
    /// passed while the program was not running; manual never scans by itself.
    /// </summary>
    public static DateTime? NextFullScan(ScheduleInput input, IndexServiceOptions options, TimeZoneInfo zone, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(zone);
        var mode = input.HasCompleteIndex ? input.Mode : UpdateMode.Automatic;
        DateTime? retry = null;
        if (input.LastAttemptEndUtc is DateTime attempt)
        {
            retry = input.State switch
            {
                RootState.Failed => attempt + IndexServiceOptions.FailureRetry(input.FailuresInARow),
                RootState.NotAnswering => attempt + options.NotAnsweringRetry,
                RootState.Unavailable => attempt + options.MinScanInterval,
                // The previous index was kept: the scan that can confirm comes as in automatic mode.
                RootState.DropNotConfirmed or RootState.EmptyNotAccepted => attempt + options.PeriodicInterval(input.LastScanDuration),
                _ => null,
            };
        }
        if (!input.HasCompleteIndex) return retry ?? DateTime.MinValue;
        if (mode == UpdateMode.Manual) return null;
        if (retry is not null && input.State != RootState.UpToDate) return retry;

        if (mode == UpdateMode.Daily)
        {
            DateTime last = input.IndexTimeUtc ?? DateTime.MinValue;
            DateTime due = LastOccurrence(input.DailyTime, zone, utcNow);
            if (last >= due) return NextOccurrence(input.DailyTime, zone, utcNow);
            DateTime earliest = input.ServiceStartUtc + options.StartupDelay;
            return due > earliest ? due : earliest;
        }

        // What changed while the program was not running is found by this scan, in every case.
        if (input.AtProgramStart) return mode == UpdateMode.Automatic ? input.ServiceStartUtc + options.AutomaticStartDelay : DateTime.MinValue;
        DateTime basis = input.LastAttemptEndUtc ?? input.IndexTimeUtc ?? DateTime.MinValue;
        if (basis == DateTime.MinValue) return DateTime.MinValue;
        DateTime periodic = basis + options.PeriodicInterval(input.LastScanDuration, mode, input.Trusted);
        if (!input.ScanWanted) return periodic;
        DateTime wanted = basis + options.NotificationGap(input.LastScanDuration, mode);
        return wanted < periodic ? wanted : periodic;
    }

    /// <summary>The most recent moment, not after <paramref name="utcNow"/>, at which the local clock showed <paramref name="time"/>.</summary>
    public static DateTime LastOccurrence(TimeOnly time, TimeZoneInfo zone, DateTime utcNow)
    {
        DateTime local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), zone);
        DateTime candidate = ToUtc(local.Date, time, zone);
        return candidate <= utcNow ? candidate : ToUtc(local.Date.AddDays(-1), time, zone);
    }

    /// <summary>The first moment after <paramref name="utcNow"/> at which the local clock shows <paramref name="time"/>.</summary>
    public static DateTime NextOccurrence(TimeOnly time, TimeZoneInfo zone, DateTime utcNow)
    {
        DateTime local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), zone);
        DateTime candidate = ToUtc(local.Date, time, zone);
        return candidate > utcNow ? candidate : ToUtc(local.Date.AddDays(1), time, zone);
    }

    static DateTime ToUtc(DateTime date, TimeOnly time, TimeZoneInfo zone)
    {
        DateTime local = DateTime.SpecifyKind(date + time.ToTimeSpan(), DateTimeKind.Unspecified);
        // A time skipped by the change to summer time does not exist that day: take the hour after it.
        if (zone.IsInvalidTime(local)) local = local.AddHours(1);
        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }
}
