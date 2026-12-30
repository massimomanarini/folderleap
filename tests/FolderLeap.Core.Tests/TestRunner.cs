using System.Diagnostics;

namespace FolderLeap.Core.Tests;

public sealed class TestRunner(string? filter)
{
    readonly Stopwatch _total = Stopwatch.StartNew();
    readonly List<string> _failed = [];
    int _passed, _skipped;

    public void Group(string title) => Console.WriteLine($"\n== {title}");

    public void Test(string name, Action body)
    {
        if (filter is not null && !name.Contains(filter, StringComparison.OrdinalIgnoreCase)) return;
        var watch = Stopwatch.StartNew();
        try
        {
            body();
            _passed++;
            Console.WriteLine($"  PASS  {name}  ({watch.ElapsedMilliseconds} ms)");
        }
        catch (SkipException e)
        {
            _skipped++;
            Console.WriteLine($"  SKIP  {name}: {e.Message}");
        }
        catch (Exception e)
        {
            _failed.Add(name);
            Console.WriteLine($"  FAIL  {name}");
            Console.WriteLine($"        {e.GetType().Name}: {e.Message.ReplaceLineEndings("\n        ")}");
        }
    }

    public int Finish()
    {
        Console.WriteLine();
        foreach (var name in _failed) Console.WriteLine($"FAILED: {name}");
        Console.WriteLine($"{_passed} passed, {_failed.Count} failed, {_skipped} skipped, {_total.Elapsed.TotalSeconds:F1} s");
        if (_passed + _failed.Count + _skipped == 0)
        {
            Console.WriteLine("No test matched the filter.");
            return 1;
        }
        return _failed.Count == 0 ? 0 : 1;
    }
}

public sealed class CheckException(string message) : Exception(message);

/// <summary>Thrown by a test that cannot run on this machine (for example: links not permitted).</summary>
public sealed class SkipException(string message) : Exception(message);

public static class Check
{
    public static void True(bool condition, string what)
    {
        if (!condition) throw new CheckException(what);
    }

    public static void Equal<T>(T expected, T actual, string what = "value")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new CheckException($"{what}: expected <{expected}>, got <{actual}>");
    }

    public static void Sequence<T>(IEnumerable<T> expected, IEnumerable<T> actual, string what = "sequence")
    {
        var e = expected.ToList();
        var a = actual.ToList();
        if (!e.SequenceEqual(a))
            throw new CheckException($"{what}:\nexpected [{string.Join(", ", e)}]\ngot      [{string.Join(", ", a)}]");
    }

    public static TException Throws<TException>(Action action, string what = "call") where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException e)
        {
            return e;
        }
        catch (Exception e)
        {
            throw new CheckException($"{what}: expected {typeof(TException).Name}, got {e.GetType().Name}: {e.Message}");
        }
        throw new CheckException($"{what}: expected {typeof(TException).Name}, nothing was thrown");
    }
}
