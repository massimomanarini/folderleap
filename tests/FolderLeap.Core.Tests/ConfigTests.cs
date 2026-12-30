namespace FolderLeap.Core.Tests;

public static class ConfigTests
{
    public static void Register(TestRunner runner)
    {
        runner.Group("Configuration");

        runner.Test("the example of the specification is read", () =>
        {
            var config = AppConfig.Parse("""
                {
                  // comments and trailing commas are tolerated
                  "roots": [
                    { "id": "clienti",  "label": "Clienti",  "path": "G:\\Il mio Drive\\Clienti", "kind": "cloud" },
                    { "id": "progetti", "label": "Progetti", "path": "\\\\nas\\progetti",         "kind": "network" },
                  ],
                  "hotkey": "Ctrl+Shift+Space",
                  "language": "auto",
                  "minScanIntervalMinutes": 5,
                  "excludeNames": ["desktop.ini", "~$*"],
                  "prefetchMaxMB": 20,
                  "dropFolder": { "enabled": false, "cleanupHours": 24 }
                }
                """);
            Check.Equal(2, config.Roots.Count);
            Check.Equal("clienti", config.Roots[0].Id);
            Check.Equal(@"G:\Il mio Drive\Clienti", config.Roots[0].Path);
            Check.Equal(RootKind.Cloud, config.Roots[0].Kind);
            Check.Equal(RootKind.Network, config.Roots[1].Kind);
            Check.Sequence(["desktop.ini", "~$*"], config.ExcludeNames);

            var again = AppConfig.Parse(config.ToJson());
            Check.Equal(@"\\nas\progetti", again.Roots[1].Path);
            Check.True(again.ToJson().Contains("\"prefetchMaxMB\": 20"), "settings of later stages survive a save");
            Check.True(again.ToJson().Contains("\"kind\": \"cloud\""), "kinds are written in lowercase");
        });

        runner.Test("defaults and missing parts", () =>
        {
            var config = AppConfig.Parse("{}");
            Check.Equal(0, config.Roots.Count);
            Check.Equal("Ctrl+Shift+Space", config.Hotkey);
            Check.Equal(5, config.MinScanIntervalMinutes);
            Check.True(config.ExcludeNames.Contains("desktop.ini"), "default exclusions");
            Check.Equal(0, config.Validate().Count, "an empty configuration is valid");
            Check.Equal(0, AppConfig.Parse("""{ "roots": null, "excludeNames": null }""").Roots.Count);
            Check.Throws<System.Text.Json.JsonException>(() => AppConfig.Parse("{ not json"));
        });

        runner.Test("save and load", () =>
        {
            using var temp = new TempFolder();
            string file = temp.PathOf("settings.json");
            Check.Equal(0, AppConfig.Load(file).Roots.Count, "a missing file gives the defaults");
            var config = new AppConfig();
            config.Roots.Add(new RootConfig { Id = "a", Label = "Archivio È", Path = temp.Root, Kind = RootKind.Network });
            config.Save(file);
            var loaded = AppConfig.Load(file);
            Check.Equal("Archivio È", loaded.Roots[0].Label);
            Check.Equal(temp.Root, loaded.Roots[0].Path);
            Check.Equal(RootKind.Network, loaded.Roots[0].Kind);
            Check.True(!File.Exists(file + ".tmp"), "no temporary file is left");
        });

        runner.Test("validation", () =>
        {
            using var temp = new TempFolder();
            string a = temp.PathOf("a"), inside = temp.PathOf("a/b"), similar = temp.PathOf("ab");
            AppConfig With(params RootConfig[] roots) => new() { Roots = [.. roots] };
            RootConfig Root(string id, string label, string path) => new() { Id = id, Label = label, Path = path };

            Check.Equal(0, With(Root("a", "A", a), Root("ab", "AB", similar)).Validate().Count, "siblings with a common prefix are fine");
            Check.Sequence(["root.nested:b"], With(Root("a", "A", a), Root("b", "B", inside)).Validate(), "inside");
            Check.Sequence(["root.nested:b"], With(Root("a", "A", inside), Root("b", "B", a)).Validate(), "container");
            Check.Sequence(["root.nested:b"], With(Root("a", "A", a), Root("b", "B", a + Path.DirectorySeparatorChar)).Validate(), "same folder");
            Check.Sequence(["root.id.duplicate:a", "root.nested:a"], With(Root("a", "A", a), Root("a", "B", a)).Validate());
            Check.Sequence(["root.label.duplicate:b"], With(Root("a", "Archivio", a), Root("b", "archivio", similar)).Validate());
            Check.Sequence(["root.label.empty:a"], With(Root("a", " ", a)).Validate());
            Check.Sequence(["root.path.invalid:a"], With(Root("a", "A", "relative/path")).Validate());
            Check.Sequence(["root.path.invalid:a"], With(Root("a", "A", "")).Validate());
            Check.Sequence(["root.id.invalid:../x"], With(Root("../x", "A", a)).Validate());
            Check.Sequence(["root.id.invalid:"], With(Root("", "A", a)).Validate());
            Check.Sequence(["hotkey.invalid"], new AppConfig { Hotkey = "Space" }.Validate());
            Check.Sequence(["minScanIntervalMinutes.invalid"], new AppConfig { MinScanIntervalMinutes = 0 }.Validate());
        });

        runner.Test("ids proposed for new roots", () =>
        {
            var config = new AppConfig();
            Check.Equal("clienti-2024", config.NewRootId("Clienti 2024"));
            Check.Equal("caffe-brusa", config.NewRootId("  Caffè Brusà! "));
            Check.Equal("root", config.NewRootId("***"));
            config.Roots.Add(new RootConfig { Id = "root" });
            config.Roots.Add(new RootConfig { Id = "root-2" });
            Check.Equal("root-3", config.NewRootId(""));
            Check.True(AppConfig.IsValidId(config.NewRootId(new string('x', 200))), "long labels give a valid id");
        });

        runner.Test("hotkeys", () =>
        {
            Check.True(Hotkey.TryParse("Ctrl+Shift+Space", out var hotkey), "default hotkey");
            Check.Equal(HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, hotkey.Modifiers);
            Check.Equal(0x20, hotkey.VirtualKey);
            Check.Equal(6, (int)hotkey.Modifiers, "MOD_CONTROL | MOD_SHIFT");
            Check.Equal("Ctrl+Shift+Space", hotkey.ToString());

            Check.True(Hotkey.TryParse(" alt + f9 ", out hotkey), "spaces and case");
            Check.Equal(new Hotkey(HotkeyModifiers.Alt, 0x78), hotkey);
            Check.True(Hotkey.TryParse("Win+Shift+k", out hotkey), "letter");
            Check.Equal(new Hotkey(HotkeyModifiers.Win | HotkeyModifiers.Shift, 'K'), hotkey);
            Check.Equal("Shift+Win+K", hotkey.ToString());
            Check.True(Hotkey.TryParse("Ctrl+0", out hotkey) && hotkey.VirtualKey == '0', "digit");
            Check.True(Hotkey.TryParse("Ctrl+F24", out hotkey) && hotkey.VirtualKey == 0x87, "F24");

            foreach (var bad in new[] { "", "Space", "Ctrl", "Ctrl+Shift", "Ctrl+A+B", "Ctrl+Ctrl+A", "Ctrl+F25", "Ctrl+F0", "Ctrl+è", "Ctrl++", null })
                Check.True(!Hotkey.TryParse(bad, out _), $"[{bad}] must be rejected");

            Check.True(Hotkey.TryParse("Ctrl+Alt+K", out hotkey) && hotkey.ClashesWithAltGr, "Ctrl+Alt is AltGr");
            Check.True(Hotkey.TryParse("Ctrl+Shift+K", out hotkey) && !hotkey.ClashesWithAltGr, "Ctrl+Shift is safe");
        });

        runner.Test("name filter", () =>
        {
            var filter = new NameFilter(AppConfig.DefaultExcludeNames);
            foreach (var name in new[] { "desktop.ini", "DESKTOP.INI", "Thumbs.db", "~$Lettera.docx", "x.tmp", "X.TMP", ".git", "node_modules", "$RECYCLE.BIN" })
                Check.True(filter.IsExcluded(name), $"{name} must be excluded");
            foreach (var name in new[] { "desktop.ini.txt", "Lettera.docx", "tmp", "x.tmp.pdf", ".gitignore", "git", "a~$b" })
                Check.True(!filter.IsExcluded(name), $"{name} must be kept");
            Check.True(!NameFilter.None.IsExcluded("desktop.ini"), "no patterns, nothing excluded");
            Check.True(new NameFilter(["report-??.pdf", " ", ""]).IsExcluded("Report-01.pdf"), "? matches one character");
            Check.True(!new NameFilter(["report-??.pdf"]).IsExcluded("report-1.pdf"), "? needs a character");
        });

        runner.Test("log file rotates and survives an unwritable path", () =>
        {
            using var temp = new TempFolder();
            string file = temp.PathOf("log.txt");
            var log = new FileLog(file, maxBytes: 200);
            for (int i = 0; i < 20; i++) log.Write("root a: scan Updated, 10 entries");
            Check.True(File.Exists(file + ".old"), "the old part is kept once");
            Check.True(new FileInfo(file).Length < 400, "the current file stays small");
            new FileLog(temp.PathOf("missing-folder/log.txt")).Write("ignored");
        });
    }
}
