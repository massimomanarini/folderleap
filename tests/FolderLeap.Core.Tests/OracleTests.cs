namespace FolderLeap.Core.Tests;

/// <summary>
/// Compares the engine with a slow, obviously correct implementation of the rules of the specification
/// on random trees and random queries. The oracle shares only <see cref="TextNormalizer"/> with the engine;
/// weights are written out as plain numbers on purpose, so a change to them has to be made twice.
/// </summary>
public static class OracleTests
{
    const int Seed = 20261230;

    static readonly string[] Pieces =
    [
        "ro", "ros", "rossi", "Rossi", "derossi", "a", "ab", "b", "e", "an", "2024", "20", "24", "2", "x1",
        "fat", "fatture", "Fatture", "fattura", "caffè", "Brusà", "è", "İ", "contr", "contratti", "pdf",
        "p", "r", "t", "prt", "studio", "nota", "f", "zz",
    ];

    static readonly string[] Separators = [" ", " ", " ", "_", ".", "-", "", "  ", " (", ") ", "'"];

    public static void Register(TestRunner runner)
    {
        runner.Group("Engine against a brute-force oracle");

        runner.Test("the oracle itself passes a known case", () =>
        {
            var tree = AcceptanceTests.Tree();
            var entries = Entries(tree.Index);
            var hits = Oracle(entries, "rossi contratti", 50, null);
            Check.Sequence([(2, 1110), (16, 1110), (8, 1060), (11, 810)], hits.Select(h => (h.Id, h.Score)));
        });

        runner.Test($"3000 random trees, 24000 random queries (seed {Seed})", () =>
        {
            var random = new Random(Seed);
            int compared = 0, nonEmpty = 0;
            for (int round = 0; round < 3000; round++)
            {
                var index = RandomIndex(random, random.Next(1, round % 10 == 0 ? 400 : 60));
                var entries = Entries(index);
                for (int n = 0; n < 8; n++)
                {
                    string query = RandomQuery(random);
                    int max = random.Next(4) == 0 ? random.Next(0, 4) : random.Next(1, 80);
                    int[]? usage = null;
                    if (random.Next(2) == 0)
                    {
                        usage = new int[index.Count];
                        for (int i = 0; i < usage.Length; i++) usage[i] = random.Next(4) == 0 ? random.Next(-2, 14) : 0;
                    }
                    var expected = Oracle(entries, query, max, usage);
                    var actual = index.Search(query, max, usage);
                    compared++;
                    if (expected.Count > 0) nonEmpty++;
                    if (!expected.SequenceEqual(actual))
                        throw new CheckException(
                            $"round {round}, query [{query}], max {max}, {index.Count} entries\n" +
                            $"expected {Describe(index, expected)}\ngot      {Describe(index, actual)}");
                }
            }
            Check.Equal(24000, compared, "queries compared");
            Check.True(nonEmpty > compared / 4, $"too few queries with results to be meaningful: {nonEmpty}");
        });
    }

    /// <summary>A large index with short random names, for cancellation and concurrency tests.</summary>
    public static NameIndex BigFlatIndex(int count)
    {
        var random = new Random(Seed);
        var builder = new NameIndexBuilder(count);
        var folders = new List<int> { builder.Add("Archive", -1, true) };
        while (builder.Count < count)
        {
            int parent = folders[random.Next(Math.Max(0, folders.Count - 50), folders.Count)];
            bool isDir = random.Next(8) == 0;
            int id = builder.Add(RandomName(random), parent, isDir);
            if (isDir) folders.Add(id);
        }
        return builder.Build();
    }

    static NameIndex RandomIndex(Random random, int count)
    {
        var builder = new NameIndexBuilder();
        var folders = new List<int> { builder.Add(RandomName(random), -1, true) };
        while (builder.Count < count)
        {
            bool root = random.Next(12) == 0;
            bool isDir = root || random.Next(3) > 0;
            int parent = root ? -1 : folders[random.Next(folders.Count)];
            int id = builder.Add(RandomName(random), parent, isDir);
            if (isDir) folders.Add(id);
        }
        return builder.Build();
    }

    static string RandomName(Random random)
    {
        string name = "";
        int pieces = random.Next(1, 4);
        for (int i = 0; i < pieces; i++)
        {
            if (i > 0) name += Separators[random.Next(Separators.Length)];
            name += Pieces[random.Next(Pieces.Length)];
        }
        if (random.Next(10) == 0) name = "(" + name + ")";
        return name;
    }

    static string RandomQuery(Random random)
    {
        int words = random.Next(40) == 0 ? random.Next(9, 22) : random.Next(1, 5);
        var parts = new List<string>();
        for (int i = 0; i < words; i++)
        {
            string piece = Pieces[random.Next(Pieces.Length)];
            switch (random.Next(6))
            {
                case 0 when piece.Length > 1:
                    int from = random.Next(piece.Length - 1);
                    piece = piece.Substring(from, random.Next(1, piece.Length - from + 1));
                    break;
                case 1:
                    piece = piece.ToUpperInvariant();
                    break;
                case 2 when parts.Count > 0:
                    piece = parts[random.Next(parts.Count)];
                    break;
            }
            parts.Add(piece);
        }
        return string.Join(random.Next(5) == 0 ? "  -" : " ", parts);
    }

    sealed record Entry(string Normalized, int Parent, bool IsDir, int Depth);

    static Entry[] Entries(NameIndex index)
    {
        var entries = new Entry[index.Count];
        for (int i = 0; i < entries.Length; i++)
        {
            int parent = index.GetParent(i);
            int depth = parent < 0 ? 0 : Math.Min(255, entries[parent].Depth + 1);
            entries[i] = new Entry(TextNormalizer.Normalize(index.GetName(i)), parent, index.IsDirectory(i), depth);
        }
        return entries;
    }

    static List<Hit> Oracle(Entry[] entries, string query, int max, int[]? usage)
    {
        var words = TextNormalizer.Normalize(query)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct().Take(16).ToArray();
        var hits = new List<Hit>();
        if (words.Length == 0) return hits;
        for (int i = 0; i < entries.Length; i++)
        {
            bool own = false, all = true;
            int sum = 0;
            foreach (var word in words)
            {
                if (Points(entries[i].Normalized, word) > 0) own = true;
                int best = 0;
                for (int e = i; e >= 0; e = entries[e].Parent) best = Math.Max(best, Points(entries[e].Normalized, word));
                if (best == 0) all = false;
                sum += best;
            }
            if (!own || !all) continue;
            int score = sum * 10 / words.Length
                + (entries[i].IsDir ? 150 : 0)
                - entries[i].Depth * 20
                + (usage is null ? 0 : Math.Clamp(usage[i], 0, 10) * 15);
            hits.Add(new Hit(i, score));
        }
        return hits.OrderByDescending(h => h.Score).ThenBy(h => h.Id).Take(max).ToList();
    }

    static int Points(string name, string word)
    {
        if (name == word) return 100;
        var nameWords = name.Split(' ');
        if (nameWords.Contains(word)) return 90;
        if (nameWords.Any(w => w.StartsWith(word, StringComparison.Ordinal))) return 70;
        return name.Contains(word, StringComparison.Ordinal) ? 40 : 0;
    }

    static string Describe(NameIndex index, List<Hit> hits) =>
        hits.Count == 0 ? "(nothing)" : string.Join(" | ", hits.Take(8).Select(h => $"{h.Id}:{index.PathOf(h.Id, '/')}={h.Score}"));
}
