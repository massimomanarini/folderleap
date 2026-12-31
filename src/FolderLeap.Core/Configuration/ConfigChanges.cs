namespace FolderLeap.Core;

/// <summary>
/// What changed between two configurations, as far as indexing is concerned. Pressing OK in Settings
/// must not disturb an archive whose settings are the same as before.
/// </summary>
/// <param name="RestartIndexing">
/// The list of archives, a name, a folder, the exclusions or a time limit changed: the index must be put
/// together again. Archives that are still the same continue from what is saved, without a new check.
/// </param>
/// <param name="ScheduleChanged">Only the update mode or its time changed somewhere: applied to the running service.</param>
/// <param name="UnchangedRootIds">Archives with the same id and folder as before (never complete when the exclusions changed).</param>
public sealed record ConfigChanges(bool RestartIndexing, bool ScheduleChanged, IReadOnlySet<string> UnchangedRootIds)
{
    public static ConfigChanges Compare(AppConfig before, AppConfig after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        bool sameRules = before.ExcludeNames.SequenceEqual(after.ExcludeNames, StringComparer.Ordinal)
            && before.MinScanIntervalMinutes == after.MinScanIntervalMinutes
            && before.FolderTimeoutSeconds == after.FolderTimeoutSeconds
            && before.UpdateWhenClosedSeconds == after.UpdateWhenClosedSeconds;
        bool sameList = before.Roots.Count == after.Roots.Count;
        bool schedule = false;
        var unchanged = new HashSet<string>(StringComparer.Ordinal);
        foreach (var root in after.Roots)
        {
            var old = before.Roots.FirstOrDefault(r => r.Id == root.Id);
            if (old is null || !string.Equals(old.Path, root.Path, StringComparison.Ordinal)) continue;
            bool sameFolders = old.ExcludeFolders.SequenceEqual(root.ExcludeFolders, StringComparer.Ordinal);
            if (!sameFolders) sameRules = false;
            if (sameFolders && before.ExcludeNames.SequenceEqual(after.ExcludeNames, StringComparer.Ordinal)) unchanged.Add(root.Id);
            if (old.Mode != root.Mode || old.DailyTime != root.DailyTime) schedule = true;
        }
        for (int i = 0; sameList && i < after.Roots.Count; i++)
        {
            RootConfig a = before.Roots[i], b = after.Roots[i];
            sameList = a.Id == b.Id && string.Equals(a.Path, b.Path, StringComparison.Ordinal)
                && string.Equals(a.Label, b.Label, StringComparison.Ordinal);
        }
        return new ConfigChanges(!(sameRules && sameList), schedule, unchanged);
    }
}
