using System.Security.Cryptography;
using System.Text.Json;

namespace FolderLeap.Core;

/// <summary>A first indexing that is not finished: what was found, and which folders are still to read.</summary>
/// <param name="Unread">Same length as the snapshot: see <see cref="FolderTree.ToSnapshot"/>.</param>
/// <param name="Elapsed">Time spent indexing so far, over all the sessions.</param>
/// <param name="FilterSignature">The exclusions in use: with other exclusions the work starts again.</param>
public sealed record PartialScan(RootSnapshot Snapshot, byte[] Unread, TimeSpan Elapsed, string FilterSignature);

/// <summary>
/// Reads and writes <see cref="PartialScan"/> in its own file, "partial-&lt;id&gt;.bin". It is never the
/// same file as the index of a completed scan, and has another signature: an unfinished indexing cannot
/// be mistaken for a complete index, by this version or by an older one.
/// Layout: as <see cref="SnapshotFile"/>, with magic "FLPX", then the elapsed time and the filter
/// signature after the root path, and a flags byte per entry (1 = folder, 2 = still to read, 4 = tried without success).
/// </summary>
public static class PartialFile
{
    const int Version = 1;
    const int HashLength = 32;
    static ReadOnlySpan<byte> Magic => "FLPX"u8;

    /// <summary>A partial indexing older than this is not continued: it starts again.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    public static void Save(string path, PartialScan partial)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(partial);
        var snapshot = partial.Snapshot;
        string temp = path + ".tmp";
        using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
        using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            var writer = new SnapshotFile.HashingWriter(file, hash);
            writer.Write(Magic);
            writer.WriteInt32(Version);
            writer.WriteInt64(snapshot.ScannedAtUtc.Ticks);
            writer.WriteString(snapshot.RootPath);
            writer.WriteInt64(partial.Elapsed.Ticks);
            writer.WriteString(partial.FilterSignature);
            writer.WriteInt32(snapshot.Count);
            for (int i = 0; i < snapshot.Count; i++)
            {
                writer.WriteInt32(snapshot.GetParent(i));
                writer.WriteByte((byte)((snapshot.IsDirectory(i) ? 1 : 0) | (partial.Unread[i] << 1)));
                writer.WriteString(snapshot.GetName(i));
            }
            writer.Flush();
            file.Write(hash.GetHashAndReset());
            file.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Null, never an exception, when the file is missing, damaged, too old or written for another folder or other exclusions.</summary>
    public static PartialScan? TryLoad(string path, string expectedRootPath, string expectedFilterSignature, DateTime utcNow)
    {
        try
        {
            if (!File.Exists(path)) return null;
            byte[] data = File.ReadAllBytes(path);
            if (data.Length < Magic.Length + HashLength) return null;
            var body = data.AsSpan(0, data.Length - HashLength);
            Span<byte> computed = stackalloc byte[HashLength];
            SHA256.HashData(body, computed);
            if (!computed.SequenceEqual(data.AsSpan(data.Length - HashLength))) return null;

            var reader = new SnapshotFile.Reader(body);
            if (!reader.ReadBytes(Magic.Length).SequenceEqual(Magic)) return null;
            if (reader.ReadInt32() != Version) return null;
            long ticks = reader.ReadInt64();
            if (ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks) return null;
            var time = new DateTime(ticks, DateTimeKind.Utc);
            if (time > utcNow + TimeSpan.FromDays(1) || utcNow - time > MaxAge) return null;
            if (!string.Equals(reader.ReadString(), expectedRootPath, StringComparison.OrdinalIgnoreCase)) return null;
            long elapsed = reader.ReadInt64();
            if (elapsed < 0 || elapsed > TimeSpan.FromDays(3650).Ticks) return null;
            string signature = reader.ReadString();
            if (!string.Equals(signature, expectedFilterSignature, StringComparison.Ordinal)) return null;
            int count = reader.ReadInt32();
            if (count < 0 || count > reader.Remaining / 9) return null;

            var names = new string[count];
            var parents = new int[count];
            var isDir = new bool[count];
            var unread = new byte[count];
            for (int i = 0; i < count; i++)
            {
                parents[i] = reader.ReadInt32();
                byte flags = reader.ReadByte();
                if (flags is not (0 or 1 or 3 or 5)) return null;
                isDir[i] = (flags & 1) != 0;
                unread[i] = (byte)(flags >> 1);
                names[i] = reader.ReadString();
            }
            if (reader.Remaining != 0) return null;
            var snapshot = new RootSnapshot(expectedRootPath, time, names, parents, isDir);
            FolderTree.FromSnapshot(snapshot, unread);     // also rejects two equal names in one folder
            return new PartialScan(snapshot, unread, new TimeSpan(elapsed), signature);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                                      or InvalidDataException or NotSupportedException)
        {
            return null;
        }
    }
}

/// <summary>
/// When each archive was last checked completely and how long that took: "scan-state.json". The index
/// file is not rewritten when a check finds nothing changed, so these two values live in a small file.
/// </summary>
public sealed class ScanStateFile
{
    public sealed class Entry
    {
        public string Path { get; set; } = "";
        public DateTime LastFullUtc { get; set; }
        public double Seconds { get; set; }
        /// <summary>The exclusions the saved index was made with (<see cref="NameFilter.Signature"/>); null in files of older versions.</summary>
        public string? Exclusions { get; set; }
        /// <summary>The exclusions changed and no complete scan has ended since: something that is no longer excluded may be missing.</summary>
        public bool NeedsScan { get; set; }
    }

    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    public Dictionary<string, Entry> Roots { get; set; } = new(StringComparer.Ordinal);

    public static ScanStateFile Load(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<ScanStateFile>(File.ReadAllText(path), Json) is { Roots: not null } state)
                return state;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            // A missing or damaged state only means one check more than needed.
        }
        return new ScanStateFile();
    }

    public void Save(string path)
    {
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
        File.Move(temp, path, overwrite: true);
    }
}
