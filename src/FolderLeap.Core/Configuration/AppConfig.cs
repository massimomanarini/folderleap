using System.Text.Json;
using System.Text.Json.Serialization;

namespace FolderLeap.Core;

public enum RootKind
{
    Local,
    Network,
    Cloud,
}

/// <summary>How an archive is kept up to date after its first indexing.</summary>
public enum UpdateMode
{
    /// <summary>Complete checks within about 5% of the time, plus changed folders as they are reported or searched.</summary>
    Automatic,
    /// <summary>As <see cref="Automatic"/>, with complete checks up to about 25% of the time.</summary>
    Frequent,
    /// <summary>One complete check a day at a chosen time, plus changed folders as they are reported or searched.</summary>
    Daily,
    /// <summary>Nothing is read again by itself: only on request.</summary>
    Manual,
}

/// <summary>One archive to index.</summary>
public sealed class RootConfig
{
    public const string DefaultUpdateTime = "13:00";

    /// <summary>Short stable identifier: lowercase letters, digits, '-' and '_'. Names the index file.</summary>
    public string Id { get; set; } = "";

    /// <summary>Name shown in results. It is searchable.</summary>
    public string Label { get; set; } = "";

    public string Path { get; set; } = "";

    public RootKind Kind { get; set; } = RootKind.Local;

    /// <summary>
    /// "automatic", "frequent", "daily" or "manual". Kept as text so that a value written by a newer
    /// version does not make the whole file unreadable: anything unknown counts as automatic.
    /// </summary>
    public string Update { get; set; } = "automatic";

    /// <summary>Time of the daily check as "HH:mm", local time. Used only when <see cref="Update"/> is "daily".</summary>
    public string UpdateTime { get; set; } = DefaultUpdateTime;

    /// <summary>
    /// Folders of this archive that are left out, as paths below the archive folder ("Windows\Temp").
    /// Each part of a path may use * and ?.
    /// </summary>
    public List<string> ExcludeFolders { get; set; } = [];

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Other { get; set; }

    [JsonIgnore]
    public UpdateMode Mode
    {
        get => ParseMode(Update);
        set => Update = value.ToString().ToLowerInvariant();
    }

    /// <summary>The time of the daily check; 13:00 when the text is not a valid time.</summary>
    [JsonIgnore]
    public TimeOnly DailyTime => TryParseTime(UpdateTime, out var time) ? time : new TimeOnly(13, 0);

    public static UpdateMode ParseMode(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "frequent" => UpdateMode.Frequent,
        "daily" => UpdateMode.Daily,
        "manual" => UpdateMode.Manual,
        _ => UpdateMode.Automatic,
    };

    public static bool TryParseTime(string? text, out TimeOnly time) =>
        TimeOnly.TryParseExact(text?.Trim(), ["HH:mm", "H:mm"], System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out time);
}

/// <summary>Content of config.json. Unknown properties are kept when the file is saved again.</summary>
public sealed class AppConfig
{
    public static readonly string[] DefaultExcludeNames =
    [
        "desktop.ini", "Thumbs.db", "~$*", "*.tmp", ".git", "node_modules", "$RECYCLE.BIN", "System Volume Information",
    ];

    public List<RootConfig> Roots { get; set; } = [];

    public string Hotkey { get; set; } = "Ctrl+Shift+Space";

    /// <summary>"auto" (language of Windows), "it" or "en".</summary>
    public string Language { get; set; } = "auto";

    public int MinScanIntervalMinutes { get; set; } = 5;

    /// <summary>A folder that delivers nothing for this long is skipped and tried again later.</summary>
    public int FolderTimeoutSeconds { get; set; } = 30;

    public List<string> ExcludeNames { get; set; } = [.. DefaultExcludeNames];

    /// <summary>
    /// While the search window is closed, folders reported as changed are read this long after the first
    /// of them, all together. With the window open they are read as they are reported.
    /// </summary>
    public int UpdateWhenClosedSeconds { get; set; } = 180;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Other { get; set; }

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>Parses the text of a configuration file. Throws <see cref="JsonException"/> when it is not valid JSON.</summary>
    public static AppConfig Parse(string json)
    {
        var config = JsonSerializer.Deserialize<AppConfig>(json, Json) ?? new AppConfig();
        config.Roots ??= [];
        config.ExcludeNames ??= [.. DefaultExcludeNames];
        config.Hotkey ??= "";
        config.Language ??= "auto";
        config.Roots.RemoveAll(r => r is null);
        foreach (var root in config.Roots)
        {
            root.Id ??= "";
            root.Label ??= "";
            root.Path ??= "";
            root.Update ??= "automatic";
            root.UpdateTime ??= RootConfig.DefaultUpdateTime;
            root.ExcludeFolders ??= [];
            root.ExcludeFolders.RemoveAll(string.IsNullOrWhiteSpace);
        }
        return config;
    }

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Loads the file, or returns the defaults when it does not exist.</summary>
    public static AppConfig Load(string path) => File.Exists(path) ? Parse(File.ReadAllText(path)) : new AppConfig();

    /// <summary>Writes through a temporary file, so an interrupted save cannot damage the configuration.</summary>
    public void Save(string path)
    {
        string temp = path + ".tmp";
        File.WriteAllText(temp, ToJson());
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>
    /// Problems that prevent the configuration from being used, as stable codes followed by the root id
    /// when one is involved (for example "root.nested:archive-2"). Empty when everything is fine.
    /// </summary>
    public List<string> Validate()
    {
        var problems = new List<string>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var paths = new List<(string Id, string Path)>();
        foreach (var root in Roots)
        {
            if (!IsValidId(root.Id)) { problems.Add($"root.id.invalid:{root.Id}"); continue; }
            if (!ids.Add(root.Id)) problems.Add($"root.id.duplicate:{root.Id}");
            if (string.IsNullOrWhiteSpace(root.Label)) problems.Add($"root.label.empty:{root.Id}");
            else if (!labels.Add(root.Label.Trim())) problems.Add($"root.label.duplicate:{root.Id}");
            if (root.Mode == UpdateMode.Daily && !RootConfig.TryParseTime(root.UpdateTime, out _))
                problems.Add($"root.updateTime.invalid:{root.Id}");
            if (root.ExcludeFolders.Any(f => !ExclusionText.IsValidFolder(f))) problems.Add($"root.excludeFolders.invalid:{root.Id}");
            string? full = TryNormalizePath(root.Path);
            if (full is null) { problems.Add($"root.path.invalid:{root.Id}"); continue; }
            foreach (var other in paths)
                if (IsSameOrInside(full, other.Path) || IsSameOrInside(other.Path, full))
                    problems.Add($"root.nested:{root.Id}");
            paths.Add((root.Id, full));
        }
        if (!global::FolderLeap.Core.Hotkey.TryParse(Hotkey, out _)) problems.Add("hotkey.invalid");
        if (MinScanIntervalMinutes < 1) problems.Add("minScanIntervalMinutes.invalid");
        if (FolderTimeoutSeconds < 1) problems.Add("folderTimeoutSeconds.invalid");
        if (UpdateWhenClosedSeconds < 1) problems.Add("updateWhenClosedSeconds.invalid");
        return problems;
    }

    /// <summary>Lowercase letters, digits, '-' and '_', at most 40 characters: safe inside a file name.</summary>
    public static bool IsValidId(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 40) return false;
        foreach (char c in id)
            if (!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')) return false;
        return true;
    }

    /// <summary>Proposes an id for a new root from its label, different from the ones in use.</summary>
    public string NewRootId(string label)
    {
        string basis = TextNormalizer.Normalize(label ?? "").Replace(' ', '-');
        basis = new string(basis.Where(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-').Take(30).ToArray()).Trim('-');
        if (basis.Length == 0) basis = "root";
        string id = basis;
        for (int n = 2; Roots.Any(r => r.Id == id); n++) id = $"{basis}-{n}";
        return id;
    }

    /// <summary>Absolute path without a trailing separator, or null when the text is not an absolute path.</summary>
    public static string? TryNormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            if (!System.IO.Path.IsPathFullyQualified(path)) return null;
            string full = System.IO.Path.GetFullPath(path);
            string trimmed = System.IO.Path.TrimEndingDirectorySeparator(full);
            return trimmed.Length == 0 ? full : trimmed;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    static bool IsSameOrInside(string path, string container)
    {
        if (string.Equals(path, container, StringComparison.OrdinalIgnoreCase)) return true;
        string prefix = System.IO.Path.EndsInDirectorySeparator(container)
            ? container
            : container + System.IO.Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
}
