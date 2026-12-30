namespace FolderLeap.Core.Tests;

/// <summary>The 17 acceptance cases of docs/spec.md, Appendix B.</summary>
public static class AcceptanceTests
{
    public static TestTree Tree() => new(
        "Clienti/Rossi/Contratti/Contratto fornitura.pdf",
        "Clienti/Rossi/Fatture/2024/Nota credito.pdf",
        "Clienti/Studio Rossi Bianchi/Contratti/",
        "Clienti/Studio Rossi Bianchi/Fatture/",
        "Clienti/Derossi/Contratti/",
        "Clienti/Caffè Brusà/Società servizi.pdf",
        "Progetti/Rossi/Contratti/");

    // query, expected first result, expected corrected query (null = no correction)
    static readonly (string Query, string Expected, string? Corrected)[] Cases =
    [
        ("rossi", "Clienti/Rossi", null),
        ("rossi contratti", "Clienti/Rossi/Contratti", null),
        ("contratti rossi", "Clienti/Rossi/Contratti", null),
        ("  ROSSI   Contratti ", "Clienti/Rossi/Contratti", null),
        ("progetti rossi contratti", "Progetti/Rossi/Contratti", null),
        ("rossi fat", "Clienti/Rossi/Fatture", null),
        ("rossi bianchi fatture", "Clienti/Studio Rossi Bianchi/Fatture", null),
        ("rossi fatture 2024", "Clienti/Rossi/Fatture/2024", null),
        ("rossi credito", "Clienti/Rossi/Fatture/2024/Nota credito.pdf", null),
        ("brusa", "Clienti/Caffè Brusà", null),
        ("caffe brusa societa", "Clienti/Caffè Brusà/Società servizi.pdf", null),
        ("dero contr", "Clienti/Derossi/Contratti", null),
        ("progetti", "Progetti", null),
        ("rossi fatutre", "Clienti/Rossi/Fatture", "rossi fatture"),
        ("rossi contrati", "Clienti/Rossi/Contratti", "rossi contratti"),
        ("derosssi contratti", "Clienti/Derossi/Contratti", "derossi contratti"),
        ("xyz", "", null),
    ];

    public static void Register(TestRunner runner)
    {
        runner.Group("Acceptance (spec, Appendix B)");
        var tree = Tree();
        for (int i = 0; i < Cases.Length; i++)
        {
            var (query, expected, corrected) = Cases[i];
            runner.Test($"B{i + 1:00} [{query}] -> {(expected.Length == 0 ? "no result" : expected)}", () =>
            {
                var result = tree.Index.SearchWithCorrection(query, 50);
                string top = result.Hits.Count == 0 ? "" : tree.Index.PathOf(result.Hits[0].Id, '/');
                Check.Equal(expected, top, "first result");
                Check.Equal(corrected, result.CorrectedQuery, "corrected query");
            });
        }
    }
}
