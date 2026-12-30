using System.Text.Json;
using System.Text.Json.Serialization;

namespace FolderLeap.Core;

public enum RootKind
{
    Local,
    Network,
    Cloud,
}

/// <summary>One archive to index.</summary>
public sealed class RootConfig
{
    /// <summary>Short stable identifier: lowercase letters, digits, '-' and '_'. Names the index file.</summary>
    public string Id { get; set; } = "";

    /// <summary>Name shown in results. It is searchable.</summary>
    public string Label { get; set; } = "";

    public string Path { get; set; } = "";

    public RootKind Kind { get; set; } = RootKind.Local;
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

    public List<string> ExcludeNames { get; set; } = [.. DefaultExcludeNames];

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
            string? full = TryNormalizePath(root.Path);
            if (full is null) { problems.Add($"root.path.invalid:{root.Id}"); continue; }
            foreach (var other in paths)
                if (IsSameOrInside(full, other.Path) || IsSameOrInside(other.Path, full))
                    problems.Add($"root.nested:{root.Id}");
            paths.Add((root.Id, full));
        }
        if (!global::FolderLeap.Core.Hotkey.TryParse(Hotkey, out _)) problems.Add("hotkey.invalid");
        if (MinScanIntervalMinutes < 1) problems.Add("minScanIntervalMinutes.invalid");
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
