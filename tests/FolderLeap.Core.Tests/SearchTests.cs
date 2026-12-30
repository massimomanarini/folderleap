namespace FolderLeap.Core.Tests;

public static class SearchTests
{
    public static void Register(TestRunner runner)
    {
        runner.Group("Search and ranking");

        runner.Test("scores follow the documented formula", () =>
        {
            var tree = AcceptanceTests.Tree();
            Check.Equal(1130, tree.Score("rossi", "Clienti/Rossi"), "whole name, folder, depth 1");
            Check.Equal(1030, tree.Score("rossi", "Clienti/Studio Rossi Bianchi"), "whole word");
            Check.Equal(830, tree.Score("ros", "Clienti/Rossi"), "word prefix");
            Check.Equal(530, tree.Score("rossi", "Clienti/Derossi"), "inside a word");
            Check.Equal(1150, tree.Score("progetti", "Progetti"), "root");
            Check.Equal(870, tree.Score("rossi credito", "Clienti/Rossi/Fatture/2024/Nota credito.pdf"), "(100 + 90) / 2 * 10 - 4 * 20");
        });

        runner.Test("order: score, then position in the index (first root wins)", () =>
            Check.Sequence(
                ["Clienti/Rossi", "Progetti/Rossi", "Clienti/Studio Rossi Bianchi", "Clienti/Derossi"],
                AcceptanceTests.Tree().Paths("rossi")));

        runner.Test("an entry is listed only if its own name has a query word", () =>
            Check.Sequence(
                [
                    "Clienti/Rossi/Contratti", "Progetti/Rossi/Contratti",
                    "Clienti/Studio Rossi Bianchi/Contratti", "Clienti/Derossi/Contratti",
                ],
                AcceptanceTests.Tree().Paths("rossi contratti")));

        runner.Test("every word must be found along the path", () =>
        {
            var tree = AcceptanceTests.Tree();
            Check.Equal(0, tree.Paths("rossi brusa").Count, "words from different branches");
            Check.Equal(0, tree.Paths("progetti fatture").Count, "words from different roots");
        });

        runner.Test("one-letter words", () =>
        {
            var tree = new TestTree("R/cba/", "R/abc/", "R/b a/", "R/a/");
            Check.Sequence(["R/a", "R/b a", "R/abc", "R/cba"], tree.Paths("a"));
            Check.Equal(1130, tree.Score("a", "R/a"));
            Check.Equal(530, tree.Score("a", "R/cba"));
            Check.Sequence(["R"], tree.Paths("r"), "the root label is searchable; children without the letter are not listed");
        });

        runner.Test("digits", () =>
        {
            // p, r, t share nothing with 2, 0, 4: a name made of those letters must not match.
            var tree = new TestTree("R/prt.txt", "R/p2r0t4/", "R/2024/", "R/Report 2024-03.pdf", "R/x20245/");
            Check.Sequence(["R/2024", "R/Report 2024-03.pdf", "R/x20245"], tree.Paths("2024"));
            Check.Sequence(["R/Report 2024-03.pdf"], tree.Paths("03 2024 report"));
        });

        runner.Test("punctuation around a name does not prevent a whole-name match", () =>
        {
            var tree = new TestTree("R/(Rossi)/", "R/_Rossi_.pdf");
            Check.Equal(1130, tree.Score("rossi", "R/(Rossi)"));
            Check.Equal(880, tree.Score("rossi", "R/_Rossi_.pdf"), "the extension is a word of the name");
        });

        runner.Test("repeated words count once", () =>
        {
            var tree = AcceptanceTests.Tree();
            Check.Sequence(tree.Index.Search("rossi", 50), tree.Index.Search("rossi ROSSI rossi", 50));
            Check.Sequence(["rossi", "fat"], NameIndex.ParseQuery(" Rossi fat ROSSI  fat "));
        });

        runner.Test("two different words may be satisfied by the same name", () =>
        {
            var tree = AcceptanceTests.Tree();
            Check.Equal("Clienti/Rossi", tree.Paths("ros rossi")[0]);
            Check.Equal(980, tree.Score("ros rossi", "Clienti/Rossi"), "(70 + 100) / 2 * 10 + 150 - 20");
        });

        runner.Test("more than 8 words are all honored", () =>
        {
            var tree = new TestTree("R/a1 a2 a3 a4 a5 a6 a7 a8 a9/");
            Check.Equal(1, tree.Paths("a1 a2 a3 a4 a5 a6 a7 a8 a9").Count, "nine words present");
            Check.Equal(0, tree.Paths("a1 a2 a3 a4 a5 a6 a7 a8 zz").Count, "ninth word absent");
        });

        runner.Test("16 distinct words are honored, further ones are ignored", () =>
        {
            var words = Enumerable.Range(1, 16).Select(i => $"w{i:00}").ToArray();
            var tree = new TestTree($"R/{string.Join(' ', words)}/");
            string all = string.Join(' ', words);
            Check.Equal(1, tree.Paths(all).Count, "16 words present");
            Check.Equal(0, tree.Paths(string.Join(' ', words[..15]) + " zz").Count, "16th word absent");
            Check.Equal(1, tree.Paths(all + " zz").Count, "the 17th word is ignored");
            Check.Equal(0, tree.Paths(string.Concat(Enumerable.Repeat("w01 ", 20)) + "zz").Count,
                "repetitions do not use up the limit");
            Check.Equal(16, NameIndex.ParseQuery(all + " zz yy").Length);
        });

        runner.Test("usage lifts an entry, up to a cap", () =>
        {
            var tree = AcceptanceTests.Tree();
            Check.Equal("Clienti/Rossi", tree.Paths("rossi")[0], "without usage");
            Check.Equal("Progetti/Rossi", tree.Paths("rossi", usage: tree.Usage(("Progetti/Rossi", 1)))[0], "one use breaks the tie");

            int id = tree.Id("Clienti/Derossi");
            int Score(int uses) => tree.Index.Search("rossi", 50, tree.Usage(("Clienti/Derossi", uses))).Single(h => h.Id == id).Score;
            Check.Equal(530, Score(0));
            Check.Equal(545, Score(1));
            Check.Equal(680, Score(10));
            Check.Equal(680, Score(1000), "capped at 10 uses");
            Check.Equal(530, Score(-5), "negative values count as zero");
        });

        runner.Test("usage never adds entries that do not match", () =>
        {
            var tree = AcceptanceTests.Tree();
            var usage = tree.Usage(("Clienti/Caffè Brusà", 10));
            Check.Sequence(tree.Paths("rossi"), tree.Paths("rossi", usage: usage));
        });

        runner.Test("max limits the results and keeps the best", () =>
        {
            var tree = AcceptanceTests.Tree();
            Check.Sequence(["Clienti/Rossi", "Progetti/Rossi"], tree.Paths("rossi", max: 2));
            Check.Equal(0, tree.Paths("rossi", max: 0).Count);
            Check.Equal(4, tree.Paths("rossi", max: int.MaxValue).Count);
        });

        runner.Test("queries without words return nothing", () =>
        {
            var tree = AcceptanceTests.Tree();
            foreach (var query in new[] { "", "   ", ".-_", "\t\n" })
                Check.Equal(0, tree.Paths(query).Count, $"[{query}]");
        });

        runner.Test("invalid arguments are rejected", () =>
        {
            var index = AcceptanceTests.Tree().Index;
            Check.Throws<ArgumentNullException>(() => index.Search(null!, 10), "null query");
            Check.Throws<ArgumentOutOfRangeException>(() => index.Search("rossi", -1), "negative max");
            Check.Throws<ArgumentException>(() => index.Search("rossi", 10, new int[3]), "usage of the wrong length");
        });

        runner.Test("accents and case in names and queries", () =>
        {
            var tree = new TestTree("R/Caffè Brusà/", "R/CAFFE BRUSA 2/", "R/caffè/");
            Check.Equal(3, tree.Paths("CAFFÈ").Count);
            Check.Equal(2, tree.Paths("brusà").Count);
            Check.Sequence(tree.Index.Search("caffe", 10), tree.Index.Search("Caffé", 10));
        });

        runner.Test("names with invalid UTF-16 can be indexed and found", () =>
        {
            var tree = new TestTree("R/bad\uD800name è.pdf");
            Check.Equal(1, tree.Paths("name e").Count);
        });

        runner.Test("a cancelled token stops the search", () =>
        {
            var index = AcceptanceTests.Tree().Index;
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Check.Throws<OperationCanceledException>(() => index.Search("rossi", 10, ct: cts.Token));
            Check.Throws<OperationCanceledException>(() => index.SearchWithCorrection("rossi", 10, ct: cts.Token));
            Check.Equal(4, index.Search("rossi", 10).Count, "the index still works afterwards");
        });

        runner.Test("cancellation interrupts a search in progress", () =>
        {
            var index = OracleTests.BigFlatIndex(400_000);
            using var cts = new CancellationTokenSource();
            using var started = new ManualResetEventSlim();
            var worker = Task.Run(() =>
            {
                started.Set();
                while (true) index.Search("a e", 50, ct: cts.Token);
            });
            started.Wait();
            Thread.Sleep(30);
            cts.Cancel();
            var e = Check.Throws<AggregateException>(() => worker.Wait(TimeSpan.FromSeconds(20)), "worker");
            Check.True(e.InnerException is OperationCanceledException, "the worker ended with OperationCanceledException");
            Check.True(index.Search("a e", 50).Count > 0, "the index still works afterwards");
        });

        runner.Test("concurrent searches give the same results", () =>
        {
            var index = OracleTests.BigFlatIndex(50_000);
            string[] queries = ["a", "an e", "rossi", "2024 f", "zz"];
            var expected = queries.Select(q => index.Search(q, 30)).ToArray();
            Parallel.For(0, 64, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
            {
                int q = i % queries.Length;
                var hits = index.Search(queries[q], 30);
                if (!hits.SequenceEqual(expected[q])) throw new CheckException($"[{queries[q]}] differs in run {i}");
            });
        });
    }
}
