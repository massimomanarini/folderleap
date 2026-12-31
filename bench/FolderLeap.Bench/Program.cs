using System.Diagnostics;
using FolderLeap.Core;

// Synthetic benchmark of the search engine. Run in Release:
//   dotnet run -c Release --project bench/FolderLeap.Bench
//   dotnet run -c Release --project bench/FolderLeap.Bench -- 300x8      (only the small size)
// A size is <top-level folders>x<files factor>. All data is made up.

string[] words =
    ("rosa bianca verdi garibaldi mazzini roma milano verona adige cavour europa pace libertà torre parco sole luna " +
     "giardino quadrifoglio aurora stella marina monte colle ponte fiume borgo castello san giovanni marco luca " +
     "pietro paolo anna lucia teresa").Split(' ');
string[] sections =
    ("Contratti,Fatture,Preventivi,Fornitori,Bilanci,Verbali,Anagrafica,Lavori straordinari,Assicurazione," +
     "Manutenzioni,Corrispondenza,Banca").Split(',');
string[] kinds =
    "fattura,verbale,preventivo,contratto,perizia,ricevuta,lettera,bilancio,planimetria,polizza,foto,convocazione".Split(',');
string[] queries = ["r", "ro", "rosa", "rosa contratti", "rosa fatture 2024", "garibaldi fattura 2025 rosa", "zzz"];

//   dotnet run -c Release --project bench/FolderLeap.Bench -- live 1000x30 420 120     (the running program: see LiveBench.cs)
//   dotnet run -c Release --project bench/FolderLeap.Bench -- prepare 1000x30 <folder>   then   -- memory <folder>
//                                                    (the memory of a process that only holds the archive)
if (args.Length == 2 && args[0] == "memory")
{
    LiveBench.Memory(args[1], OperatingSystem.IsWindows() ? @"B:\bench" : "/bench");
    return;
}
string? prepare = args.Length == 3 && args[0] == "prepare" ? args[2] : null;
bool live = args.Length > 0 && (args[0] == "live" || prepare is not null);
var sizeArgs = args.Where(a => System.Text.RegularExpressions.Regex.IsMatch(a, @"^\d+x\d+$")).ToArray();
var sizes = sizeArgs.Length > 0
    ? sizeArgs.Select(a => a.Split('x')).Select(p => (int.Parse(p[0]), int.Parse(p[1]))).ToArray()
    : [(300, 8), (500, 30), (1000, 40)];
var numbers = args.Where(a => int.TryParse(a, out _)).Select(int.Parse).ToArray();

Console.WriteLine($"{Environment.ProcessorCount} logical cores, {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}, " +
                  $"{System.Runtime.InteropServices.RuntimeInformation.OSDescription}");
#if DEBUG
Console.WriteLine("WARNING: Debug build. Numbers are meaningless: run with -c Release.");
#endif

foreach (var (clients, filesFactor) in sizes)
{
    long baseline = GC.GetTotalMemory(true);
    var names = new List<string>();
    var parents = new List<int>();
    var isDir = new List<bool>();
    int Add(string name, int parent, bool dir)
    {
        names.Add(name);
        parents.Add(parent);
        isDir.Add(dir);
        return names.Count - 1;
    }

    var random = new Random(1);
    int root = Add("Archivio", -1, true);
    for (int c = 0; c < clients; c++)
    {
        int client = Add($"Cliente {words[random.Next(words.Length)]} {words[random.Next(words.Length)]} {random.Next(1, 200)}", root, true);
        foreach (var section in sections)
        {
            int sectionId = Add(section, client, true);
            for (int year = 2022; year <= 2026; year++)
            {
                int yearId = Add(year.ToString(), sectionId, true);
                int files = (filesFactor / 2 + random.Next(filesFactor)) / 2 + 1;
                for (int f = 0; f < files; f++)
                    Add($"{kinds[random.Next(kinds.Length)]} {words[random.Next(words.Length)]} " +
                        $"{year}-{random.Next(1, 13):00}-{random.Next(1, 29):00} n{random.Next(10000)}.pdf", yearId, false);
            }
        }
    }

    if (live)
    {
        // "scans 1500": the steady state with complete scans at their real times, for that many seconds.
        int withScans = Array.IndexOf(args, "scans") is >= 0 and var at && at + 1 < args.Length ? int.Parse(args[at + 1]) : 0;
        LiveBench.Run(names, parents, isDir, queries, withScans > 0 ? 0 : numbers.Length > 0 ? numbers[0] : 0, withScans > 0 ? 0 : numbers.Length > 1 ? numbers[1] : 0,
            !args.Contains("noscan"), prepare, withScans);
        continue;
    }

    // Build: best of three, from names already in memory.
    NameIndex index = NameIndex.Empty;
    double build = double.MaxValue;
    for (int i = 0; i < 3; i++)
    {
        var watch = Stopwatch.StartNew();
        index = NameIndex.Create(names, parents, isDir);
        build = Math.Min(build, watch.Elapsed.TotalMilliseconds);
    }

    // What an update of single folders costs besides reading them: the list becomes a tree, the tree a list again.
    try
    {
        var snapshot = new RootSnapshot("/bench", DateTime.UtcNow, names.ToArray(), parents.ToArray(), isDir.ToArray());
        double toTree = double.MaxValue, toList = double.MaxValue;
        for (int i = 0; i < 3; i++)
        {
            var watch = Stopwatch.StartNew();
            var tree = FolderTree.FromSnapshot(snapshot);
            toTree = Math.Min(toTree, watch.Elapsed.TotalMilliseconds);
            watch.Restart();
            var again = tree.ToSnapshot("/bench", DateTime.UtcNow, out _);
            toList = Math.Min(toList, watch.Elapsed.TotalMilliseconds);
            if (again.Count != snapshot.Count) throw new InvalidOperationException("The tree lost entries.");
        }
        Console.WriteLine($"\n{snapshot.Count:N0} entries   folder update: list to tree {toTree:F0} ms, tree to list {toList:F0} ms (plus one index build)");
    }
    catch (ArgumentException)
    {
        // The made-up data of the largest size repeats a name inside a folder, which a real folder cannot do.
        Console.WriteLine("\nfolder update: not measured, the made-up data has two equal names in one folder");
    }

    // Memory: everything the index keeps alive, original names included.
    names = [];
    parents = [];
    isDir = [];
    long memory = GC.GetTotalMemory(true) - baseline;
    Console.WriteLine($"{index.Count:N0} entries   build {build:F0} ms   index memory {memory / 1048576.0:F1} MB");

    foreach (var query in queries)
        for (int i = 0; i < 120; i++) index.Search(query, 50);
    Thread.Sleep(300);  // let tiered compilation finish
    foreach (var query in queries)
        for (int i = 0; i < 60; i++) index.Search(query, 50);

    foreach (var query in queries)
    {
        var times = new double[200];
        int hits = 0;
        for (int i = 0; i < times.Length; i++)
        {
            long t0 = Stopwatch.GetTimestamp();
            hits = index.Search(query, 50).Count;
            times[i] = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        }
        Array.Sort(times);
        Console.WriteLine($"  {query,-30} median {times[100],7:F2} ms   p95 {times[190],7:F2} ms   hits {hits}");
    }

    foreach (var query in new[] { "garibladi fatutre", "rosa contrati 2024" })
    {
        var times = new double[20];
        string? corrected = null;
        for (int i = 0; i < times.Length; i++)
        {
            long t0 = Stopwatch.GetTimestamp();
            corrected = index.SearchWithCorrection(query, 50).CorrectedQuery;
            times[i] = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        }
        Array.Sort(times);
        Console.WriteLine($"  typo: {query,-24} median {times[10],7:F2} ms   -> {corrected ?? "(no correction)"}");
    }
}
