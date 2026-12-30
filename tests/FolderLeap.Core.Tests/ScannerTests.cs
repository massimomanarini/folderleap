namespace FolderLeap.Core.Tests;

public static class ScannerTests
{
    static List<string> Paths(RootSnapshot snapshot)
    {
        var paths = new List<string>();
        for (int i = 0; i < snapshot.Count; i++)
        {
            string path = snapshot.GetName(i) + (snapshot.IsDirectory(i) ? "/" : "");
            for (int p = snapshot.GetParent(i); p >= 0; p = snapshot.GetParent(p)) path = snapshot.GetName(p) + "/" + path;
            paths.Add(path);
        }
        return paths;
    }

    static RootSnapshot Completed(ScanResult result)
    {
        Check.Equal(ScanStatus.Completed, result.Status, "scan status");
        return result.Snapshot ?? throw new CheckException("no snapshot");
    }

    public static void Register(TestRunner runner)
    {
        runner.Group("Scanning");

        runner.Test("folders and files are listed, each folder's entries together and sorted", () =>
        {
            using var temp = new TempFolder().Make(
                "Rossi/Contratti/b.pdf", "Rossi/Contratti/A.pdf", "Rossi/Fatture/2024/nota.pdf", "Bianchi/", "zeta.txt", ".hidden");
            var snapshot = Completed(new DirectoryScanner().Scan(temp.Root));
            Check.Sequence(
                [
                    ".hidden", "Bianchi/", "Rossi/", "zeta.txt",
                    "Rossi/Contratti/", "Rossi/Fatture/",
                    "Rossi/Contratti/A.pdf", "Rossi/Contratti/b.pdf",
                    "Rossi/Fatture/2024/", "Rossi/Fatture/2024/nota.pdf",
                ],
                Paths(snapshot));
            Check.Equal(temp.Root, snapshot.RootPath);
            Check.True((DateTime.UtcNow - snapshot.ScannedAtUtc).Duration() < TimeSpan.FromMinutes(1), "scan time is now");
        });

        runner.Test("two scans of the same content are identical", () =>
        {
            using var temp = new TempFolder().Make("b/2.txt", "a/1.txt", "C/3.txt", "a/x/", "b/y/z.txt");
            var scanner = new DirectoryScanner();
            Check.True(Completed(scanner.Scan(temp.Root)).ContentEquals(Completed(scanner.Scan(temp.Root))), "same entries, same order");
        });

        runner.Test("excluded names are skipped and excluded folders are not entered", () =>
        {
            using var temp = new TempFolder().Make(
                "Rossi/desktop.ini", "Rossi/~$Lettera.docx", "Rossi/Lettera.docx", "Rossi/x.TMP",
                "node_modules/pkg/index.js", ".git/config", "Thumbs.db", "keep.tmp.pdf");
            var lister = new FaultyLister(FileSystemLister.Instance);
            var scanner = new DirectoryScanner(lister, new NameFilter(AppConfig.DefaultExcludeNames));
            Check.Sequence(["keep.tmp.pdf", "Rossi/", "Rossi/Lettera.docx"], Paths(Completed(scanner.Scan(temp.Root))));
            Check.Equal(2, lister.Calls, "only the root and Rossi are read");
        });

        runner.Test("links are listed but not followed, so loops end", () =>
        {
            using var temp = new TempFolder().Make("a/b/file.txt", "other/target.txt");
            try
            {
                Directory.CreateSymbolicLink(temp.PathOf("a/b/loop"), temp.PathOf("a"));
                Directory.CreateSymbolicLink(temp.PathOf("a/shortcut"), temp.PathOf("other"));
                File.CreateSymbolicLink(temp.PathOf("a/file-link.txt"), temp.PathOf("other/target.txt"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                throw new SkipException("this account cannot create symbolic links (" + e.GetType().Name + ")");
            }
            var snapshot = Completed(new DirectoryScanner().Scan(temp.Root));
            Check.Sequence(
                [
                    "a/", "other/",
                    "a/b/", "a/file-link.txt", "a/shortcut/",
                    "a/b/file.txt", "a/b/loop/",
                    "other/target.txt",
                ],
                Paths(snapshot));
        });

        runner.Test("a missing root, or a file instead of a folder, is 'unavailable'", () =>
        {
            using var temp = new TempFolder().Make("file.txt");
            var scanner = new DirectoryScanner();
            var missing = scanner.Scan(temp.PathOf("nowhere"));
            Check.Equal(ScanStatus.RootUnavailable, missing.Status);
            Check.True(missing.Snapshot is null, "no snapshot");
            Check.Equal("NotFound", missing.ErrorKind);
            Check.Equal(ScanStatus.RootUnavailable, scanner.Scan(temp.PathOf("file.txt")).Status, "a file");
            Check.Throws<ArgumentException>(() => scanner.Scan(""), "empty path");
        });

        runner.Test("an empty root is a completed scan with no entries", () =>
        {
            using var temp = new TempFolder();
            Check.Equal(0, Completed(new DirectoryScanner().Scan(temp.Root)).Count);
        });

        runner.Test("an I/O error in a folder keeps the previous content of that branch", () =>
        {
            using var temp = new TempFolder().Make("Rossi/Contratti/a.pdf", "Rossi/Contratti/2024/b.pdf", "Rossi/Fatture/c.pdf", "Bianchi/d.pdf");
            var lister = new FaultyLister(FileSystemLister.Instance);
            var scanner = new DirectoryScanner(lister, NameFilter.None);
            var first = Completed(scanner.Scan(temp.Root));

            // Changes everywhere, then the Contratti folder of Rossi stops answering.
            temp.Make("Rossi/Fatture/new.pdf", "Rossi/Contratti/unseen.pdf");
            File.Delete(temp.PathOf("Bianchi/d.pdf"));
            lister.Failures[temp.PathOf("Rossi/Contratti")] = () => new IOException("network error");

            var result = scanner.Scan(temp.Root, first);
            var paths = Paths(Completed(result));
            Check.Equal(1, result.FailedDirectories, "failed");
            Check.Equal(1, result.CarriedOverDirectories, "carried over");
            Check.Sequence(
                [
                    "Bianchi/", "Rossi/",
                    "Rossi/Contratti/", "Rossi/Fatture/",
                    "Rossi/Contratti/2024/", "Rossi/Contratti/a.pdf", "Rossi/Contratti/2024/b.pdf",
                    "Rossi/Fatture/c.pdf", "Rossi/Fatture/new.pdf",
                ],
                paths, "old branch kept, the rest updated");

            lister.Failures.Clear();
            var healed = Paths(Completed(scanner.Scan(temp.Root, result.Snapshot)));
            Check.True(healed.Contains("Rossi/Contratti/unseen.pdf"), "once readable again the branch is refreshed");
        });

        runner.Test("an I/O error without previous data leaves the folder empty", () =>
        {
            using var temp = new TempFolder().Make("Rossi/Contratti/a.pdf", "Bianchi/d.pdf");
            var lister = new FaultyLister(FileSystemLister.Instance);
            lister.Failures[temp.PathOf("Rossi")] = () => new IOException("network error");
            var result = new DirectoryScanner(lister, NameFilter.None).Scan(temp.Root);
            Check.Sequence(["Bianchi/", "Rossi/", "Bianchi/d.pdf"], Paths(Completed(result)));
            Check.Equal(1, result.FailedDirectories);
            Check.Equal(0, result.CarriedOverDirectories);
        });

        runner.Test("a folder that may not be read is listed empty, old content is not kept", () =>
        {
            using var temp = new TempFolder().Make("Rossi/Riservato/a.pdf", "Rossi/b.pdf");
            var lister = new FaultyLister(FileSystemLister.Instance);
            var scanner = new DirectoryScanner(lister, NameFilter.None);
            var first = Completed(scanner.Scan(temp.Root));
            lister.Failures[temp.PathOf("Rossi/Riservato")] = () => new UnauthorizedAccessException();
            var result = scanner.Scan(temp.Root, first);
            Check.Sequence(["Rossi/", "Rossi/b.pdf", "Rossi/Riservato/"], Paths(Completed(result)));
            Check.Equal(1, result.DeniedDirectories);
            Check.Equal(0, result.FailedDirectories);
        });

        runner.Test("a folder removed during the scan is not an error", () =>
        {
            using var temp = new TempFolder().Make("Rossi/Contratti/a.pdf");
            var lister = new FaultyLister(FileSystemLister.Instance);
            var scanner = new DirectoryScanner(lister, NameFilter.None);
            var first = Completed(scanner.Scan(temp.Root));
            lister.Failures[temp.PathOf("Rossi/Contratti")] = () => new DirectoryNotFoundException();
            var result = scanner.Scan(temp.Root, first);
            Check.Sequence(["Rossi/", "Rossi/Contratti/"], Paths(Completed(result)), "its old content is not carried over");
            Check.Equal(0, result.FailedDirectories);
        });

        runner.Test("if the root fails or disappears during the scan, the scan is void", () =>
        {
            using var temp = new TempFolder().Make("Rossi/Contratti/a.pdf", "Bianchi/d.pdf");
            var lister = new FaultyLister(FileSystemLister.Instance);
            var scanner = new DirectoryScanner(lister, NameFilter.None);
            var first = Completed(scanner.Scan(temp.Root));

            lister.Failures[temp.Root] = () => new IOException("device not ready");
            var rootFails = scanner.Scan(temp.Root, first);
            Check.Equal(ScanStatus.RootUnavailable, rootFails.Status, "root listing fails");
            Check.Equal("IOException", rootFails.ErrorKind);

            lister.Failures.Clear();
            lister.Failures[temp.PathOf("Rossi")] = () =>
            {
                lister.Missing.Add(temp.Root);      // the drive goes away while a folder is being read
                return new IOException("network error");
            };
            Check.Equal(ScanStatus.RootUnavailable, scanner.Scan(temp.Root, first).Status, "root lost midway");

            lister.Failures[temp.Root] = () => new UnauthorizedAccessException();
            lister.Missing.Clear();
            Check.Equal(ScanStatus.RootUnavailable, scanner.Scan(temp.Root, first).Status, "root not readable");
        });

        runner.Test("a scan can be cancelled", () =>
        {
            using var temp = new TempFolder().Make("a/b/c.txt");
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Check.Throws<OperationCanceledException>(() => new DirectoryScanner().Scan(temp.Root, null, cts.Token));
        });

        runner.Test("reading one folder for display", () =>
        {
            using var temp = new TempFolder().Make("b.txt", "A/", "desktop.ini", "c/");
            var scanner = new DirectoryScanner(FileSystemLister.Instance, new NameFilter(AppConfig.DefaultExcludeNames));
            Check.Sequence(["A/", "b.txt", "c/"], scanner.ListFolder(temp.Root).Select(i => i.Name + (i.IsDirectory ? "/" : "")));
            Check.Throws<DirectoryNotFoundException>(() => scanner.ListFolder(temp.PathOf("missing")));
        });

        runner.Test("scanning does not need to read file content", () =>
        {
            if (OperatingSystem.IsWindows()) throw new SkipException("uses Unix permissions");
            if (Environment.UserName == "root") throw new SkipException("root ignores file permissions");
            using var temp = new TempFolder().Make("a/secret.pdf");
            File.SetUnixFileMode(temp.PathOf("a/secret.pdf"), UnixFileMode.None);
            Check.Sequence(["a/", "a/secret.pdf"], Paths(Completed(new DirectoryScanner().Scan(temp.Root))));
        });
    }
}
