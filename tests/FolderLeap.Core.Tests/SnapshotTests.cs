using System.Security.Cryptography;

namespace FolderLeap.Core.Tests;

public static class SnapshotTests
{
    static RootSnapshot Sample(string rootPath) => new(
        rootPath,
        new DateTime(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc),
        ["Rossi", "Contratti", "Caffè Brusà.pdf", "bad\uD800name.txt", "Bianchi"],
        [-1, 0, 1, 1, -1],
        [true, true, false, false, true]);

    public static void Register(TestRunner runner)
    {
        runner.Group("Saved index");

        runner.Test("save and load give back the same snapshot", () =>
        {
            using var temp = new TempFolder();
            string file = temp.PathOf("index-a.bin");
            var saved = Sample(temp.Root);
            SnapshotFile.Save(file, saved);
            var loaded = SnapshotFile.TryLoad(file, temp.Root) ?? throw new CheckException("not loaded");
            Check.True(saved.ContentEquals(loaded), "same entries");
            Check.Equal("bad\uD800name.txt", loaded.GetName(3), "invalid UTF-16 survives");
            Check.Equal(saved.ScannedAtUtc, loaded.ScannedAtUtc);
            Check.Equal(DateTimeKind.Utc, loaded.ScannedAtUtc.Kind);
            Check.Equal(temp.Root, loaded.RootPath);
            Check.True(!File.Exists(file + ".tmp"), "no temporary file is left");

            SnapshotFile.Save(file, new RootSnapshot(temp.Root, DateTime.UtcNow, [], [], []));
            Check.Equal(0, SnapshotFile.TryLoad(file, temp.Root)!.Count, "an empty snapshot replaces the file");
        });

        runner.Test("a file written for another path is ignored; case of the path does not matter", () =>
        {
            using var temp = new TempFolder();
            string file = temp.PathOf("index-a.bin");
            SnapshotFile.Save(file, Sample(temp.Root));
            Check.True(SnapshotFile.TryLoad(file, temp.Root + "-other") is null, "other path");
            Check.True(SnapshotFile.TryLoad(file, temp.Root.ToUpperInvariant()) is not null, "same path, other case");
        });

        runner.Test("damaged files are ignored, never an exception", () =>
        {
            using var temp = new TempFolder();
            string file = temp.PathOf("index-a.bin");
            SnapshotFile.Save(file, Sample(temp.Root));
            byte[] good = File.ReadAllBytes(file);

            Check.True(SnapshotFile.TryLoad(temp.PathOf("missing.bin"), temp.Root) is null, "missing file");
            for (int position = 0; position < good.Length; position += 7)
            {
                var bad = (byte[])good.Clone();
                bad[position] ^= 0x40;
                File.WriteAllBytes(file, bad);
                Check.True(SnapshotFile.TryLoad(file, temp.Root) is null, $"byte {position} changed");
            }
            foreach (int length in new[] { 0, 1, 4, 31, 32, 40, good.Length - 1, good.Length - 32 })
            {
                File.WriteAllBytes(file, good[..length]);
                Check.True(SnapshotFile.TryLoad(file, temp.Root) is null, $"truncated to {length} bytes");
            }
            File.WriteAllBytes(file, [.. good, 0]);
            Check.True(SnapshotFile.TryLoad(file, temp.Root) is null, "extra byte");
            File.WriteAllText(file, "this is not an index");
            Check.True(SnapshotFile.TryLoad(file, temp.Root) is null, "text file");
            File.WriteAllBytes(file, good);
            Check.True(SnapshotFile.TryLoad(file, temp.Root) is not null, "the intact file still loads");
        });

        runner.Test("a file with a valid hash but invalid content is ignored", () =>
        {
            using var temp = new TempFolder();
            string file = temp.PathOf("index-a.bin");
            SnapshotFile.Save(file, new RootSnapshot("R", new DateTime(1, DateTimeKind.Utc), ["a", "b"], [-1, 0], [true, false]));
            byte[] good = File.ReadAllBytes(file);
            Check.True(SnapshotFile.TryLoad(file, "R") is not null, "baseline");

            // Layout: 4 magic, 4 version, 8 ticks, 4 + 2 path "R", 4 count, then entries of 4 + 1 + 4 + 2 bytes.
            void Rewrite(int offset, params byte[] bytes)
            {
                var data = good[..^32];
                bytes.CopyTo(data, offset);
                File.WriteAllBytes(file, [.. data, .. SHA256.HashData(data)]);
            }

            Rewrite(4, 99, 0, 0, 0);
            Check.True(SnapshotFile.TryLoad(file, "R") is null, "unknown version");
            Rewrite(26, 5, 0, 0, 0);
            Check.True(SnapshotFile.TryLoad(file, "R") is null, "first entry points to a later parent");
            Rewrite(30, 0);
            Check.True(SnapshotFile.TryLoad(file, "R") is null, "the parent of the second entry is a file");
            Rewrite(22, 0xFF, 0xFF, 0xFF, 0x7F);
            Check.True(SnapshotFile.TryLoad(file, "R") is null, "absurd count");
            Rewrite(31, 0xFF, 0xFF, 0xFF, 0x7F);
            Check.True(SnapshotFile.TryLoad(file, "R") is null, "absurd name length");
            Rewrite(31, 0, 0, 0, 0);
            Check.True(SnapshotFile.TryLoad(file, "R") is null, "empty name");
        });

        runner.Test("snapshot invariants", () =>
        {
            Check.Throws<ArgumentException>(() => new RootSnapshot("R", DateTime.UtcNow, ["a", "b"], [1, -1], [true, true]), "child first");
            Check.Throws<ArgumentException>(() => new RootSnapshot("R", DateTime.UtcNow, ["a", "b"], [-1, 0], [false, false]), "file as parent");
            Check.Throws<ArgumentException>(() => new RootSnapshot("R", DateTime.UtcNow, ["a", ""], [-1, 0], [true, false]), "empty name");
            Check.Throws<ArgumentException>(() => new RootSnapshot("R", DateTime.UtcNow, ["a"], [-1, 0], [true]), "lengths");
            Check.Throws<ArgumentException>(() => new RootSnapshot("R", DateTime.UtcNow, ["a"], [-2], [true]), "parent below -1");

            var snapshot = Sample("R");
            Check.Sequence([0, 4], snapshot.Children(-1));
            Check.Sequence([2, 3], snapshot.Children(1));
            Check.Sequence([], snapshot.Children(4));
            Check.Equal(-1, snapshot.Find([]));
            Check.Equal(2, snapshot.Find(["Rossi", "Contratti", "Caffè Brusà.pdf"]));
            Check.Equal(-2, snapshot.Find(["Rossi", "contratti"]), "names are compared exactly");
            Check.Equal(-2, snapshot.Find(["Bianchi", "Contratti"]));
        });

        runner.Test("rule 3: a much smaller scan needs a second, agreeing scan", () =>
        {
            var guard = new SnapshotGuard();
            Check.Equal(GuardDecision.Accept, guard.Evaluate(null, 0), "first scan, even if empty");
            Check.Equal(GuardDecision.Accept, guard.Evaluate(0, 1000), "nothing before");
            Check.Equal(GuardDecision.Accept, guard.Evaluate(1000, 5000), "growth");
            Check.Equal(GuardDecision.Accept, guard.Evaluate(1000, 700), "exactly 30% fewer is still accepted");
            Check.Equal(GuardDecision.KeepPreviousDropNotConfirmed, guard.Evaluate(1000, 699), "over 30% fewer");
            Check.Equal(699, guard.PendingCount);
            Check.Equal(GuardDecision.Accept, guard.Evaluate(1000, 690), "second scan agrees");
            Check.Equal(null, guard.PendingCount);
        });

        runner.Test("rule 3: scans that disagree do not confirm each other", () =>
        {
            var guard = new SnapshotGuard();
            Check.Equal(GuardDecision.KeepPreviousDropNotConfirmed, guard.Evaluate(1000, 600));
            Check.Equal(GuardDecision.KeepPreviousDropNotConfirmed, guard.Evaluate(1000, 300), "still shrinking: not stable yet");
            Check.Equal(GuardDecision.KeepPreviousDropNotConfirmed, guard.Evaluate(1000, 100));
            Check.Equal(GuardDecision.Accept, guard.Evaluate(1000, 105), "now two scans agree");
        });

        runner.Test("rule 3: a recovered root clears the pending drop", () =>
        {
            var guard = new SnapshotGuard();
            Check.Equal(GuardDecision.KeepPreviousDropNotConfirmed, guard.Evaluate(1000, 200));
            Check.Equal(GuardDecision.Accept, guard.Evaluate(1000, 990), "back to normal");
            Check.Equal(GuardDecision.KeepPreviousDropNotConfirmed, guard.Evaluate(990, 200), "an old pending count does not confirm a new drop");
        });

        runner.Test("rule 3: an empty scan never replaces a non-empty index", () =>
        {
            var guard = new SnapshotGuard();
            for (int i = 0; i < 5; i++)
                Check.Equal(GuardDecision.KeepPreviousEmpty, guard.Evaluate(3, 0), $"empty scan {i + 1}");
            Check.Equal(GuardDecision.Accept, guard.Evaluate(3, 3));
            Check.Equal(GuardDecision.KeepPreviousDropNotConfirmed, guard.Evaluate(3, 1), "small archives follow the same rule");
            Check.Equal(GuardDecision.Accept, guard.Evaluate(3, 1));
        });
    }
}
