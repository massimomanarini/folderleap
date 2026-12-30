namespace FolderLeap.Core;

/// <summary>How well a query word was found in a name. Higher is better.</summary>
public enum MatchKind
{
    None = 0,
    /// <summary>Somewhere inside a word: "oss" in "Rossi".</summary>
    Inside = 1,
    /// <summary>At the start of a word: "ros" in "Studio Rossi".</summary>
    WordPrefix = 2,
    /// <summary>A whole word: "rossi" in "Studio Rossi".</summary>
    WholeWord = 3,
    /// <summary>The whole name: "rossi" for "Rossi".</summary>
    WholeName = 4,
}

/// <summary>
/// Every number that decides the order of results lives here, so that ranking can be tuned in one place.
/// Score = average word points * <see cref="WordScale"/> + <see cref="FolderBonus"/> (folders only)
/// - depth * <see cref="DepthPenalty"/> + min(uses, <see cref="UsageCapUses"/>) * <see cref="UsagePointsPerUse"/>.
/// </summary>
public static class Scoring
{
    public const int WholeNamePoints = 100;
    public const int WholeWordPoints = 90;
    public const int WordPrefixPoints = 70;
    public const int InsidePoints = 40;

    /// <summary>Multiplier applied to the average of the word points.</summary>
    public const int WordScale = 10;

    public const int FolderBonus = 150;

    /// <summary>Subtracted for every level below a configured root.</summary>
    public const int DepthPenalty = 20;

    public const int UsagePointsPerUse = 15;

    /// <summary>Uses beyond this number add nothing more.</summary>
    public const int UsageCapUses = 10;

    /// <summary>A past use counts half after this many days.</summary>
    public const double UsageHalfLifeDays = 30;

    /// <summary>Typo correction: words shorter than this are never corrected.</summary>
    public const int CorrectionMinLength = 4;

    /// <summary>Typo correction: words longer than this are never corrected.</summary>
    public const int CorrectionMaxLength = 64;

    /// <summary>Typo correction: from this length on, two errors are tolerated instead of one.</summary>
    public const int CorrectionTwoErrorsFromLength = 8;

    /// <summary>Points for a single query word.</summary>
    public static int Points(MatchKind kind) => kind switch
    {
        MatchKind.WholeName => WholeNamePoints,
        MatchKind.WholeWord => WholeWordPoints,
        MatchKind.WordPrefix => WordPrefixPoints,
        MatchKind.Inside => InsidePoints,
        _ => 0,
    };

    /// <summary>Final score of an entry whose words have already been summed.</summary>
    public static int Combine(int sumOfWordPoints, int wordCount, bool isDirectory, int depth, int uses)
    {
        int score = sumOfWordPoints * WordScale / wordCount;
        if (isDirectory) score += FolderBonus;
        score -= depth * DepthPenalty;
        score += Math.Clamp(uses, 0, UsageCapUses) * UsagePointsPerUse;
        return score;
    }

    /// <summary>
    /// Usage is stored per path as a decayed counter and the time of the last use.
    /// This is the counter after <paramref name="elapsed"/> has passed.
    /// </summary>
    public static double DecayUsage(double counter, TimeSpan elapsed)
    {
        if (!(counter > 0)) return 0;
        if (elapsed <= TimeSpan.Zero) return counter;
        return counter * Math.Pow(0.5, elapsed.TotalDays / UsageHalfLifeDays);
    }

    /// <summary>The counter to store after one more use.</summary>
    public static double RegisterUse(double counter, TimeSpan sinceLastUse) => DecayUsage(counter, sinceLastUse) + 1;

    /// <summary>The whole number of uses to pass to the search for an entry.</summary>
    public static int EffectiveUses(double counter, TimeSpan sinceLastUse) =>
        (int)Math.Min(UsageCapUses, Math.Round(DecayUsage(counter, sinceLastUse), MidpointRounding.AwayFromZero));
}
