using System.Security.Cryptography;

namespace FolderLeap.Core;

/// <summary>What <see cref="ChangesFile"/> holds besides the listings.</summary>
/// <param name="Baseline">Entries when the last complete scan was accepted.</param>
/// <param name="RemovedSinceBaseline">Entries removed since then by updates of single folders.</param>
public sealed record SavedChanges(List<SavedListing> Listings, int Baseline, int RemovedSinceBaseline);

/// <summary>
/// The small part of an index on disk: "changes-&lt;id&gt;.bin", the folders that changed since the file of
/// the index ("index-&lt;id&gt;.bin") was written, each with its complete content. Saving what changed costs
/// what changed: the large file is written again only when the two parts are merged.
///
/// The file names the index file it belongs to by that file's SHA-256, and is ignored with any other.
/// Layout (little endian): magic "FLCH", int32 version, 32 bytes of hash, int32 baseline, int32 removed,
/// int32 number of folders; per folder: byte 1 when new, int32 depth, the names of its path, int32 number
/// of entries, then per entry a flags byte (1 = folder, 2 = folder of the index file that is still
/// there) and the name; finally the SHA-256 of all the preceding bytes. Strings as in
/// <see cref="SnapshotFile"/>.
/// </summary>
public static class ChangesFile
{
    const int Version = 1;
    const int HashLength = 32;
    static ReadOnlySpan<byte> Magic => "FLCH"u8;

    public static void Save(string path, ReadOnlySpan<byte> indexFileHash, SavedChanges changes)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(changes);
        if (indexFileHash.Length != HashLength) throw new ArgumentException("Not a SHA-256.", nameof(indexFileHash));
        string temp = path + ".tmp";
        using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
        using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            var writer = new SnapshotFile.HashingWriter(file, hash);
            writer.Write(Magic);
            writer.WriteInt32(Version);
            writer.Write(indexFileHash);
            writer.WriteInt32(changes.Baseline);
            writer.WriteInt32(changes.RemovedSinceBaseline);
            writer.WriteInt32(changes.Listings.Count);
            foreach (var listing in changes.Listings)
            {
                writer.WriteByte(listing.IsNew ? (byte)1 : (byte)0);
                writer.WriteInt32(listing.Path.Length);
                foreach (var name in listing.Path) writer.WriteString(name);
                writer.WriteInt32(listing.Items.Count);
                foreach (var item in listing.Items)
                {
                    writer.WriteByte((byte)((item.IsDirectory ? 1 : 0) | (item.Kept ? 2 : 0)));
                    writer.WriteString(item.Name);
                }
            }
            writer.Flush();
            file.Write(hash.GetHashAndReset());
            file.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Null, never an exception, when the file is missing, damaged, or belongs to another index file.</summary>
    public static SavedChanges? TryLoad(string path, ReadOnlySpan<byte> indexFileHash)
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
            if (!reader.ReadBytes(HashLength).SequenceEqual(indexFileHash)) return null;
            int baseline = reader.ReadInt32(), removed = reader.ReadInt32();
            if (baseline < 0 || removed < 0) return null;
            int count = reader.ReadInt32();
            if (count < 0 || count > reader.Remaining / 9) return null;
            var listings = new List<SavedListing>(count);
            for (int i = 0; i < count; i++)
            {
                bool isNew = reader.ReadByte() != 0;
                int depth = reader.ReadInt32();
                if (depth < 0 || depth > reader.Remaining / 4) return null;
                var names = new string[depth];
                for (int d = 0; d < depth; d++) names[d] = reader.ReadString();
                int entries = reader.ReadInt32();
                if (entries < 0 || entries > reader.Remaining / 5) return null;
                var items = new List<SavedItem>(entries);
                for (int e = 0; e < entries; e++)
                {
                    byte flags = reader.ReadByte();
                    if (flags is not (0 or 1 or 3)) return null;
                    items.Add(new SavedItem(reader.ReadString(), (flags & 1) != 0, (flags & 2) != 0));
                }
                listings.Add(new SavedListing(names, isNew, items));
            }
            if (reader.Remaining != 0) return null;
            return new SavedChanges(listings, baseline, removed);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                                      or InvalidDataException or NotSupportedException)
        {
            return null;
        }
    }
}
