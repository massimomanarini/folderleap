namespace FolderLeap.Core;

public enum GuardDecision
{
    /// <summary>The new scan replaces the previous index.</summary>
    Accept,
    /// <summary>Much smaller than before: the previous index stays until a second scan agrees.</summary>
    KeepPreviousDropNotConfirmed,
    /// <summary>Nothing found where there was something: the previous index stays.</summary>
    KeepPreviousEmpty,
}

/// <summary>
/// Rule 3 of the specification for one root: never replace a good index with a broken one.
/// A scan that finds over 30% fewer entries is accepted only when the following scan finds about
/// the same number. A scan that finds nothing where there were entries is never accepted on its own:
/// an archive that is mounted but not yet populated looks exactly like that.
/// </summary>
public sealed class SnapshotGuard
{
    /// <summary>A scan is suspicious when it has lost more than this percentage of the entries.</summary>
    public const int MaxDropPercent = 30;

    /// <summary>Two reduced scans agree when their counts differ by at most this percentage.</summary>
    public const int AgreementPercent = 10;

    int? _pendingCount;

    /// <summary>Count of the reduced scan waiting for confirmation, if any.</summary>
    public int? PendingCount => _pendingCount;

    public GuardDecision Evaluate(int? previousCount, int newCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(newCount);
        if (previousCount is not int previous || previous == 0)
        {
            _pendingCount = null;
            return GuardDecision.Accept;
        }
        if (newCount == 0)
        {
            _pendingCount = null;
            return GuardDecision.KeepPreviousEmpty;
        }
        if ((long)newCount * 100 >= (long)previous * (100 - MaxDropPercent))
        {
            _pendingCount = null;
            return GuardDecision.Accept;
        }
        if (_pendingCount is int pending && Math.Abs((long)newCount - pending) * 100 <= (long)pending * AgreementPercent)
        {
            _pendingCount = null;
            return GuardDecision.Accept;
        }
        _pendingCount = newCount;
        return GuardDecision.KeepPreviousDropNotConfirmed;
    }

    /// <summary>Forgets a reduced scan that is waiting for confirmation.</summary>
    public void Reset() => _pendingCount = null;
}
