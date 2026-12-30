namespace FolderLeap.Core.Tests;

public static class CorrectionTests
{
    public static void Register(TestRunner runner)
    {
        runner.Group("Typo correction");

        runner.Test("no correction while the query finds something", () =>
        {
            // "fatt" is not a word of the index, but it finds Fatture: nothing must be corrected.
            var result = AcceptanceTests.Tree().Index.SearchWithCorrection("rossi fatt", 10);
            Check.True(result.Hits.Count > 0, "has results");
            Check.Equal(null, result.CorrectedQuery);
        });

        runner.Test("no corrected query is reported when the correction finds nothing either", () =>
        {
            // "contrati" can be corrected, but no Contratti folder sits under Bianchi.
            var tree = new TestTree("A/Bianchi/", "B/Contratti/");
            Check.Equal("bianchi contratti", tree.Index.Correct("bianchi contrati"));
            var result = tree.Index.SearchWithCorrection("bianchi contrati", 10);
            Check.Equal(0, result.Hits.Count, "hits");
            Check.Equal(null, result.CorrectedQuery);
        });

        runner.Test("words under 4 letters are not corrected", () =>
        {
            var tree = new TestTree("R/Roma/", "R/Rho/");
            Check.Equal(null, tree.Index.Correct("rox"));
            Check.Equal("roma", tree.Index.Correct("romx"));
        });

        runner.Test("words with digits are neither corrected nor used as corrections", () =>
        {
            var tree = new TestTree("R/Pratica2024/", "R/Modello730/");
            Check.Equal(null, tree.Index.Correct("pratica2025"), "a code is not corrected");
            Check.Equal(null, tree.Index.Correct("modelloo730"), "a code is not corrected");
            Check.Equal(null, tree.Index.Correct("modellox"), "a code is not a correction target");
        });

        runner.Test("one error under 8 letters, two from 8", () =>
        {
            var tree = new TestTree("R/Fatture/", "R/Contratti/");
            Check.Equal("fatture", tree.Index.Correct("fatutre"), "transposition");
            Check.Equal("fatture", tree.Index.Correct("fattre"), "missing letter");
            Check.Equal(null, tree.Index.Correct("fatxxre"), "two errors in 7 letters");
            Check.Equal("contratti", tree.Index.Correct("contrxttx"), "two errors in 9 letters");
            Check.Equal(null, tree.Index.Correct("cxntrxttx"), "three errors");
        });

        runner.Test("a word that occurs inside any name is left alone", () =>
        {
            // "fattura" occurs only inside "Fattura2024", which is not a correction target.
            // It must not be turned into "fatture".
            var tree = new TestTree("R/Fattura2024.pdf", "R/Fatture/");
            Check.Equal(null, tree.Index.Correct("fattura"));
            Check.Equal(null, tree.Index.Correct("attur"));
        });

        runner.Test("ties go to the most frequent word, then alphabetical", () =>
        {
            var tree = new TestTree("R/Marta/", "R/Marco/a/Marco/", "R/Mario/b/Mario/");
            Check.Equal("marco", tree.Index.Correct("marxo"), "marco and mario are both at distance 1 and equally frequent");
            var frequent = new TestTree("R/Marco/", "R/Mario/", "R/x/Mario/");
            Check.Equal("mario", frequent.Index.Correct("marxo"), "mario is more frequent");
        });

        runner.Test("only the unknown words change", () =>
        {
            var tree = AcceptanceTests.Tree();
            Check.Equal("rossi fatture 2024", tree.Index.Correct("Rossi  FATUTRE 2024"));
            Check.Equal(null, tree.Index.Correct("rossi fatture"));
            Check.Equal(null, tree.Index.Correct(""));
        });

        runner.Test("very long words are skipped", () =>
        {
            var tree = AcceptanceTests.Tree();
            Check.Equal(null, tree.Index.Correct(new string('a', 100_000)));
            Check.Equal(0, tree.Index.SearchWithCorrection(new string('a', 100_000) + " rossi", 10).Hits.Count);
            Check.Equal(null, tree.Index.Correct(new string('a', 65)));
        });

        runner.Test("correction can be cancelled", () =>
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Check.Throws<OperationCanceledException>(() => AcceptanceTests.Tree().Index.Correct("fatutre", cts.Token));
        });
    }
}
