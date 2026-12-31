using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace FolderLeap.Core;

/// <summary>
/// The state of every archive as text, to read on screen and to send to the developer. Like the log it
/// is in English and holds figures, times and error types only. Archives are called "Archive 1",
/// "Archive 2" by their position in the settings; the name the user gave them appears only when asked
/// for, on the user's own screen, and never in the text that is copied.
/// </summary>
public static class DiagnosticsReport
{
    /// <summary>What the program itself is using: memory and processor time since it started.</summary>
    public sealed record ProcessFigures(long WorkingSetBytes, long ManagedBytes, TimeSpan ProcessorTime)
    {
        public static ProcessFigures Current()
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            return new ProcessFigures(process.WorkingSet64, GC.GetTotalMemory(false), process.TotalProcessorTime);
        }
    }

    /// <param name="startedUtc">When the program started.</param>
    /// <param name="logTail">The last lines of the log. By rule it has no names in it; the ids written by version 0.1.0 are taken out here.</param>
    /// <param name="includeLabels">True only for showing on the user's own screen.</param>
    public static string Build(IReadOnlyList<RootStatus> statuses, DateTime utcNow, DateTime startedUtc,
        IReadOnlyList<string>? logTail = null, bool includeLabels = false, TimeZoneInfo? zone = null, int maxBlockedReaders = 3,
        ProcessFigures? process = null)
    {
        ArgumentNullException.ThrowIfNull(statuses);
        zone ??= TimeZoneInfo.Local;
        var c = CultureInfo.InvariantCulture;
        var text = new StringBuilder();
        DateTime local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), zone);
        var offset = zone.GetUtcOffset(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc));
        text.AppendLine(c, $"{AppInfo.Name} {AppInfo.Version} diagnostics");
        text.AppendLine(c, $"Time: {local:yyyy-MM-dd HH:mm} (UTC{(offset < TimeSpan.Zero ? "-" : "+")}{offset:hh\\:mm}), running for {Span(utcNow - startedUtc)}");
        text.AppendLine(c, $"System: {RuntimeInformation.OSDescription}, {RuntimeInformation.FrameworkDescription}, {Environment.ProcessorCount} processors");
        process ??= ProcessFigures.Current();
        var running = utcNow - startedUtc;
        double share = running > TimeSpan.Zero ? process.ProcessorTime / running * 100 : 0;
        text.AppendLine(c, $"Program: {process.WorkingSetBytes / 1048576.0:F0} MB of memory in use ({process.ManagedBytes / 1048576.0:F0} MB of data), " +
                           $"processor time since start {Span(process.ProcessorTime)} ({share:F2}% of one processor)");
        if (statuses.Count > 0)
            text.AppendLine(statuses[0].Resting
                ? "Search window: closed. Changed folders are collected and read every few minutes."
                : "Search window: open. Changed folders are read as they are reported.");
        text.AppendLine(c, $"Archives: {statuses.Count}");
        foreach (var s in statuses)
        {
            text.AppendLine();
            text.AppendLine(includeLabels ? string.Create(c, $"Archive {s.Number}: {s.Label}") : string.Create(c, $"Archive {s.Number}"));
            text.AppendLine(c, $"  kind: {s.Kind.ToString().ToLowerInvariant()}, update: {s.Mode.ToString().ToLowerInvariant()}");
            text.AppendLine(c, $"  state: {State(s)}");
            string index = s.HasCompleteIndex ? "complete" : s.EntryCount > 0 ? "first indexing not finished" : "none";
            text.Append(c, $"  index: {index}, {s.EntryCount:N0} entries");
            if (s.IndexTimeUtc is DateTime time) text.Append(c, $", checked completely {Span(utcNow - time)} ago");
            if (s.LastScanDuration is TimeSpan duration) text.Append(c, $", last scan took {Span(duration)}");
            text.AppendLine();
            if (s.IsScanning || (!s.HasCompleteIndex && s.ScanElapsed > TimeSpan.Zero))
            {
                text.Append(c, $"  {(s.IsScanning ? "scan in progress" : "scan so far")}: {s.ScanEntries:N0} entries, {s.ScanFolders:N0} folders read, {Span(s.ScanElapsed)}");
                if (s.IsScanning && s.LastProgressUtc is DateTime progress) text.Append(c, $", last folder read {Span(utcNow - progress)} ago");
                text.AppendLine();
            }
            string next = s.IsScanning ? "running now"
                : s.NextCheckUtc is not DateTime due ? "none planned"
                : due <= utcNow ? "now"
                : string.Create(c, $"{TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(due, DateTimeKind.Utc), zone):yyyy-MM-dd HH:mm} (in {Span(due - utcNow)})");
            text.AppendLine(c, $"  next complete scan: {next}");
            text.AppendLine(c, $"  complete scans: {Schedule(s)}");
            text.AppendLine(c, $"  folders not read: error {s.FailedDirectories - s.TimedOutDirectories}, no answer {s.TimedOutDirectories}, " +
                               $"not permitted {s.DeniedDirectories}, too deep {s.TooDeepDirectories}; entry limit reached: {YesNo(s.LimitReached)}");
            if (s.ErrorKinds.Length > 0) text.AppendLine(c, $"  errors: {s.ErrorKinds}");
            text.AppendLine(c, $"  calls that have not returned: {s.BlockedReaders} of at most {maxBlockedReaders}");
            text.AppendLine(c, $"  change notifications: {(s.Notifications.Length == 0 ? "unknown" : s.Notifications)}, {s.NotificationsReceived:N0} received, {s.FoldersWaiting:N0} folders waiting");
            text.Append(c, $"  folder updates: {s.FolderUpdates:N0}");
            if (s.LastFolderUpdateUtc is DateTime update) text.Append(c, $", last {Span(utcNow - update)} ago");
            text.AppendLine(c, $"; held back: {YesNo(s.UpdateHeldBack)}");
            text.AppendLine(c, $"  changed since the index file was written: {s.PendingChanges:N0} entries in {s.ChangedFolders:N0} folders; " +
                               $"parts of the index put together {s.Merges:N0} times since start");
        }
        if (logTail is { Count: > 0 })
        {
            text.AppendLine();
            text.AppendLine(c, $"Log, last {logTail.Count} lines:");
            foreach (var line in logTail) text.AppendLine(WithoutOldIds(line));
        }
        return text.ToString();
    }

    /// <summary>
    /// Version 0.1.0 wrote "root clients: ..." in the log, with an id made from the name of the archive.
    /// After an update those lines are still in the file: they are shown without it.
    /// </summary>
    static string WithoutOldIds(string line) =>
        Regex.Replace(line, @"^(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d )root [a-z0-9_-]{1,40}: ", "$1archive (0.1.0 log): ", RegexOptions.CultureInvariant);

    static string State(RootStatus s) => s.State switch
    {
        RootState.NotScannedYet when s.IsScanning => "first indexing in progress",
        RootState.NotScannedYet => "first indexing not finished, waiting to continue",
        RootState.UpToDate => s.IsScanning ? "up to date, scan in progress" : "up to date",
        RootState.Unavailable => "not reachable",
        RootState.DropNotConfirmed => "last scan found far fewer entries: previous index kept, waiting for a second scan",
        RootState.EmptyNotAccepted => "last scan found nothing: previous index kept",
        RootState.NotAnswering => "not answering: too many calls have not returned",
        RootState.Failed => "last scan ended with an error",
        _ => s.State.ToString(),
    };

    /// <summary>Which schedule of complete scans applies to an archive, and why.</summary>
    static string Schedule(RootStatus s)
    {
        string trust = $"change notifications relied on: {YesNo(s.NotificationsTrusted)} ({(s.TrustReason.Length == 0 ? "not known" : s.TrustReason)})";
        return s.Mode switch
        {
            UpdateMode.Manual => "only on request",
            UpdateMode.Daily => "once a day; " + trust,
            UpdateMode.Frequent => "frequent, up to a quarter of the time; " + trust,
            _ when s.NotificationsTrusted => "rare, as a safety check, every 6 hours or more; " + trust,
            _ => "within about 5% of the time; " + trust,
        };
    }

    static string YesNo(bool value) => value ? "yes" : "no";

    static string Span(TimeSpan span)
    {
        var c = CultureInfo.InvariantCulture;
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        if (span < TimeSpan.FromSeconds(1)) return string.Create(c, $"{span.TotalMilliseconds:F0} ms");
        if (span < TimeSpan.FromMinutes(2)) return string.Create(c, $"{span.TotalSeconds:F0} s");
        if (span < TimeSpan.FromHours(2)) return string.Create(c, $"{span.TotalMinutes:F0} min");
        if (span < TimeSpan.FromDays(2)) return string.Create(c, $"{(int)span.TotalHours} h {span.Minutes} min");
        return string.Create(c, $"{span.TotalDays:F1} days");
    }
}
