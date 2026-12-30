using System.Reflection;

namespace FolderLeap.Core;

/// <summary>
/// Who made FolderLeap and where to find it: the one place for these values.
/// The addresses are only shown and opened on request; the program never contacts them itself.
/// </summary>
public static class AppInfo
{
    public const string Name = "FolderLeap";
    public const string Developer = "Massimo Manarini";
    public const string Email = "info@massimomanarini.it";
    public const string LinkedInUrl = "https://www.linkedin.com/in/massimomanarini/";
    public const string RepositoryUrl = "https://github.com/massimomanarini/folderleap";
    public const string LicenseName = "Apache License 2.0";
    public const string LicenseUrl = RepositoryUrl + "/blob/main/LICENSE";

    /// <summary>Address that opens the mail program with a new message to the developer.</summary>
    public const string MailtoUrl = "mailto:" + Email;

    /// <summary>
    /// Version of the program, as set once in Directory.Build.props and stamped on every assembly
    /// (for example "0.1.0"). Build metadata after '+' is left out.
    /// </summary>
    public static string Version { get; } = ReadVersion(typeof(AppInfo).Assembly);

    public static string ReadVersion(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        string? informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            int plus = informational.IndexOf('+');
            return plus < 0 ? informational : informational[..plus];
        }
        return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}
