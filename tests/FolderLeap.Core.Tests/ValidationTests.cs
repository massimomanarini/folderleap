namespace FolderLeap.Core.Tests;

public static class ValidationTests
{
    public static void Register(TestRunner runner)
    {
        runner.Group("Index invariants");

        runner.Test("a child before its parent is rejected", () =>
        {
            var builder = new NameIndexBuilder();
            builder.Add("Root", -1, true);
            Check.Throws<ArgumentOutOfRangeException>(() => builder.Add("Child", 2, true), "forward parent");
            Check.Throws<ArgumentOutOfRangeException>(() => builder.Add("Self", 1, true), "self parent");
            Check.Throws<ArgumentOutOfRangeException>(() => builder.Add("Negative", -2, true), "parent below -1");
            Check.Equal(1, builder.Count, "rejected entries are not added");
        });

        runner.Test("Create rejects a child before its parent", () =>
            Check.Throws<ArgumentOutOfRangeException>(() =>
                NameIndex.Create(["Child", "Root"], [1, -1], [true, true])));

        runner.Test("Create rejects lists of different lengths", () =>
            Check.Throws<ArgumentException>(() => NameIndex.Create(["Root"], [-1, 0], [true])));

        runner.Test("a file cannot have children", () =>
        {
            var builder = new NameIndexBuilder();
            int root = builder.Add("Root", -1, true);
            int file = builder.Add("a.pdf", root, false);
            Check.Throws<ArgumentException>(() => builder.Add("b.pdf", file, false));
        });

        runner.Test("a root must be a folder", () =>
            Check.Throws<ArgumentException>(() => new NameIndexBuilder().Add("a.pdf", -1, false)));

        runner.Test("empty and null names are rejected", () =>
        {
            var builder = new NameIndexBuilder();
            Check.Throws<ArgumentException>(() => builder.Add("", -1, true), "empty");
            Check.Throws<ArgumentNullException>(() => builder.Add(null!, -1, true), "null");
        });

        runner.Test("a builder cannot be reused", () =>
        {
            var builder = new NameIndexBuilder();
            builder.Add("Root", -1, true);
            builder.Build();
            Check.Throws<InvalidOperationException>(() => builder.Add("X", -1, true), "Add after Build");
            Check.Throws<InvalidOperationException>(() => builder.Build(), "second Build");
        });

        runner.Test("accessors", () =>
        {
            var tree = AcceptanceTests.Tree();
            var index = tree.Index;
            int file = tree.Id("Clienti/Rossi/Fatture/2024/Nota credito.pdf");
            Check.Equal(17, index.Count, "count");
            Check.Equal("Nota credito.pdf", index.GetName(file));
            Check.Equal(tree.Id("Clienti/Rossi/Fatture/2024"), index.GetParent(file));
            Check.Equal(false, index.IsDirectory(file));
            Check.Equal(4, index.GetDepth(file));
            Check.Equal(tree.Id("Clienti"), index.GetRoot(file));
            Check.Equal(@"Clienti\Rossi\Fatture\2024\Nota credito.pdf", index.PathOf(file));
            Check.Equal(@"Rossi\Fatture\2024\Nota credito.pdf", index.RelativePathOf(file));
            Check.Equal("", index.RelativePathOf(tree.Id("Progetti")));
            Check.Equal(-1, index.GetParent(tree.Id("Progetti")));
            Check.Equal(tree.Id("Progetti"), index.GetRoot(tree.Id("Progetti/Rossi/Contratti")));
            Check.Throws<ArgumentOutOfRangeException>(() => index.GetName(17), "id too large");
            Check.Throws<ArgumentOutOfRangeException>(() => index.PathOf(-1), "negative id");
        });

        runner.Test("depth saturates at 255 and deep trees still work", () =>
        {
            var builder = new NameIndexBuilder();
            int parent = builder.Add("Root", -1, true);
            for (int i = 0; i < 300; i++) parent = builder.Add("level", parent, true);
            int leaf = builder.Add("target.pdf", parent, false);
            var index = builder.Build();
            Check.Equal(255, index.GetDepth(leaf));
            var hits = index.Search("root target", 5);
            Check.Equal(1, hits.Count, "hits");
            Check.Equal(leaf, hits[0].Id);
        });

        runner.Test("empty index", () =>
        {
            Check.Equal(0, NameIndex.Empty.Count);
            Check.Equal(0, NameIndex.Empty.Search("rossi", 10).Count);
            Check.Equal(null, NameIndex.Empty.Correct("rossi"));
        });

        runner.Test("usage counter decays with a 30 day half-life", () =>
        {
            Check.Equal(4.0, Scoring.DecayUsage(8, TimeSpan.FromDays(30)));
            Check.Equal(8.0, Scoring.DecayUsage(8, TimeSpan.Zero));
            Check.Equal(8.0, Scoring.DecayUsage(8, TimeSpan.FromDays(-3)), "clock moved back");
            Check.Equal(0.0, Scoring.DecayUsage(double.NaN, TimeSpan.Zero), "corrupted value");
            Check.Equal(5.0, Scoring.RegisterUse(8, TimeSpan.FromDays(30)));
            Check.Equal(1.0, Scoring.RegisterUse(0, TimeSpan.FromDays(400)));
            Check.Equal(4, Scoring.EffectiveUses(8, TimeSpan.FromDays(30)));
            Check.Equal(10, Scoring.EffectiveUses(500, TimeSpan.Zero), "capped");
            Check.Equal(0, Scoring.EffectiveUses(1, TimeSpan.FromDays(60)), "an old single use fades out");
        });
    }
}
