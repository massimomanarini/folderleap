using System.Text.RegularExpressions;

namespace FolderLeap.Core.Tests;

public static class PresentationTests
{
    public static void Register(TestRunner runner)
    {
        runner.Group("Texts and display");

        runner.Test("English and Italian define the same texts with the same placeholders", () =>
        {
            var english = UiText.All("");
            var italian = UiText.All("it");
            Check.True(english.Count > 40, $"English texts found: {english.Count}");
            Check.Sequence(english.Keys.Order(StringComparer.Ordinal), italian.Keys.Order(StringComparer.Ordinal), "keys");
            foreach (var (key, text) in english)
            {
                Check.True(text.Trim().Length > 0 && italian[key].Trim().Length > 0, $"{key} is empty");
                Check.Sequence(Placeholders(text), Placeholders(italian[key]), $"placeholders of {key}");
            }
        });

        runner.Test("the language can be chosen", () =>
        {
            UiText.SetLanguage("it");
            Check.Equal("Esci", UiText.Get("Tray.Exit"));
            Check.Equal("Risultati per: rossi", UiText.Format("Search.ResultsFor", "rossi"));
            UiText.SetLanguage("EN");
            Check.Equal("Exit", UiText.Get("Tray.Exit"));
            UiText.SetLanguage("auto");
            Check.True(UiText.Get("Tray.Exit") is "Exit" or "Esci", "auto gives one of the two languages");
            UiText.SetLanguage("en");
            Check.Equal("No.Such.Key", UiText.Get("No.Such.Key"), "an unknown key is returned as it is");
        });

        runner.Test("every configuration problem has a message", () =>
        {
            UiText.SetLanguage("en");
            string[] codes =
            [
                "root.id.invalid:x", "root.id.duplicate:x", "root.label.empty:x", "root.label.duplicate:x",
                "root.path.invalid:x", "root.nested:x", "hotkey.invalid", "hotkey.altgr", "minScanIntervalMinutes.invalid",
                "root.updateTime.invalid:x", "folderTimeoutSeconds.invalid",
            ];
            var messages = StatusText.Problems(codes);
            Check.Equal(codes.Length, messages.Count);
            Check.True(messages.All(m => !m.StartsWith("Problem.", StringComparison.Ordinal)), "no raw key is shown");
            Check.Equal(1, StatusText.Problems(["root.nested:a", "root.nested:b"]).Count, "no repetitions");
        });

        runner.Test("status line", () =>
        {
            UiText.SetLanguage("en");
            var now = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
            RootStatus Status(string label, RootState state, int minutesAgo = -1, int failed = 0) =>
                new(label.ToLowerInvariant(), label, state, minutesAgo < 0 ? 0 : 10, minutesAgo < 0 ? null : now.AddMinutes(-minutesAgo), null, failed, false)
                { HasCompleteIndex = minutesAgo >= 0 };

            Check.Equal("", StatusText.Summary([Status("Clienti", RootState.UpToDate, 3)], now), "nothing to say when all is well");
            Check.Equal("Clienti: not reachable, index from 40 min ago", StatusText.Summary([Status("Clienti", RootState.Unavailable, 40)], now));
            Check.Equal("Clienti: not reachable", StatusText.Summary([Status("Clienti", RootState.Unavailable)], now));
            Check.Equal(
                "Clienti: first indexing not finished (0 items so far), it continues shortly   \u00B7   Progetti: 2 folders could not be read",
                StatusText.Summary([Status("Clienti", RootState.NotScannedYet), Status("Progetti", RootState.UpToDate, 1, failed: 2)], now));
            Check.True(StatusText.Summary([], now).Contains("Settings"), "no roots: point to the settings");

            UiText.SetLanguage("it");
            Check.Equal("Clienti: non raggiungibile, indice di 40 min fa", StatusText.Summary([Status("Clienti", RootState.Unavailable, 40)], now));
            Check.Equal("Clienti: risulta vuoto, resta l'indice precedente", StatusText.Summary([Status("Clienti", RootState.EmptyNotAccepted, 5)], now));
            UiText.SetLanguage("en");
            Check.Equal("less than a minute", StatusText.Age(TimeSpan.FromSeconds(20)));
            Check.Equal("59 min", StatusText.Age(TimeSpan.FromMinutes(59.9)));
            Check.Equal("47 h", StatusText.Age(TimeSpan.FromHours(47.5)));
            Check.Equal("3 d", StatusText.Age(TimeSpan.FromDays(3.2)));
        });

        runner.Test("developer and project details are complete and well formed", () =>
        {
            Check.Equal("FolderLeap", AppInfo.Name);
            Check.True(AppInfo.Developer.Length > 0, "developer");
            Check.True(Regex.IsMatch(AppInfo.Email, @"^[^@\s]+@[^@\s]+\.[a-z]+$"), "email");
            Check.Equal("mailto:" + AppInfo.Email, AppInfo.MailtoUrl);
            foreach (var url in new[] { AppInfo.LinkedInUrl, AppInfo.RepositoryUrl, AppInfo.LicenseUrl })
                Check.True(Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https", $"{url} must be an https address");
            Check.True(AppInfo.LicenseUrl.StartsWith(AppInfo.RepositoryUrl, StringComparison.Ordinal), "the licence link points into the repository");
            Check.True(Regex.IsMatch(AppInfo.Version, @"^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$"), $"version '{AppInfo.Version}' must look like 1.2.3");
            Check.Equal(AppInfo.Version, AppInfo.ReadVersion(typeof(NameIndex).Assembly), "read from the assembly");
        });

        runner.Test("long paths are shortened in the middle", () =>
        {
            string[] parts = ["Clienti", "Rossi", "Fatture", "2024", "Nota credito.pdf"];
            Check.Equal("Clienti › Rossi › Fatture › 2024 › Nota credito.pdf", PathDisplay.Compose(parts, 200));
            Check.Equal("Clienti › … › 2024 › Nota credito.pdf", PathDisplay.Compose(parts, 40));
            Check.Equal("Clienti › … › Nota credito.pdf", PathDisplay.Compose(parts, 31));
            Check.Equal("… › Nota credito.pdf", PathDisplay.Compose(parts, 25));
            Check.Equal("… › Nota credito.pdf", PathDisplay.Compose(parts, 3), "the item itself always stays");
            Check.Equal("Clienti › Rossi", PathDisplay.Compose(["Clienti", "Rossi"], 5), "nothing to drop with two parts");
            Check.Equal("Clienti", PathDisplay.Compose(["Clienti"], 2));
            Check.Equal("", PathDisplay.Compose([], 10));
            for (int width = 0; width < 60; width++)
            {
                string line = PathDisplay.Compose(parts, width);
                Check.True(line.EndsWith("Nota credito.pdf", StringComparison.Ordinal), $"width {width}");
                Check.True(line.Length <= Math.Max(width, "… › Nota credito.pdf".Length), $"width {width}: '{line}' is too long");
            }
        });
    }

    static List<string> Placeholders(string text) =>
        Regex.Matches(text, @"\{\d+\}").Select(m => m.Value).Distinct().Order(StringComparer.Ordinal).ToList();
}
