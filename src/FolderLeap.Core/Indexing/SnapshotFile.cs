using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace FolderLeap.Core;

/// <summary>
/// Reads and writes a <see cref="RootSnapshot"/> as a binary file.
/// Layout (little endian): magic "FLIX", int32 version, int64 scan time (UTC ticks), root path,
/// int32 count, then per entry: int32 parent, byte isDirectory, name; finally the SHA-256 of all the
/// preceding bytes. A string is an int32 length in UTF-16 code units followed by the code units, so
/// names that are not valid Unicode survive unchanged.
/// </summary>
public static class SnapshotFile
{
    const int Version = 1;
    const int HashLength = 32;
    const int MaxNameLength = 32_767;
    static ReadOnlySpan<byte> Magic => "FLIX"u8;

    /// <summary>
    /// Writes to a temporary file in the same folder and then replaces the target, so a crash
    /// never leaves a half-written index in place of a good one.
    /// </summary>
    /// <returns>The SHA-256 that ends the file: it identifies this exact content.</returns>
    public static byte[] Save(string path, RootSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(snapshot);
        return Save(path, snapshot.RootPath, snapshot.ScannedAtUtc, snapshot.Count, writer =>
        {
            for (int i = 0; i < snapshot.Count; i++)
            {
                writer.WriteInt32(snapshot.GetParent(i));
                writer.WriteByte(snapshot.IsDirectory(i) ? (byte)1 : (byte)0);
                writer.WriteString(snapshot.GetName(i));
            }
        });
    }

    /// <summary>
    /// Writes the content of an index in the same format, straight from its compact form. The file is the
    /// one <see cref="Save(string, RootSnapshot)"/> writes for <see cref="ArchiveIndex.ToSnapshot"/>.
    /// </summary>
    public static byte[] Save(string path, string rootPath, DateTime scannedAtUtc, ArchiveIndex index)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(rootPath);
        ArgumentNullException.ThrowIfNull(index);
        return Save(path, rootPath, scannedAtUtc, index.Count, writer =>
            index.ForEachEntry((parent, isDirectory, name) =>
            {
                writer.WriteInt32(parent);
                writer.WriteByte(isDirectory ? (byte)1 : (byte)0);
                writer.WriteChars(name);
            }));
    }

    static byte[] Save(string path, string rootPath, DateTime scannedAtUtc, int count, Action<HashingWriter> entries)
    {
        string temp = path + ".tmp";
        byte[] digest;
        using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
        using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            var writer = new HashingWriter(file, hash);
            writer.Write(Magic);
            writer.WriteInt32(Version);
            writer.WriteInt64(scannedAtUtc.Ticks);
            writer.WriteString(rootPath);
            writer.WriteInt32(count);
            entries(writer);
            writer.Flush();
            digest = hash.GetHashAndReset();
            file.Write(digest);
            file.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
        return digest;
    }

    /// <summary>
    /// Loads a snapshot. Returns null, never throws, when the file is missing, damaged, of another
    /// version, or was written for a different root path: the caller simply scans again.
    /// </summary>
    public static RootSnapshot? TryLoad(string path, string expectedRootPath) => TryLoad(path, expectedRootPath, out _);

    /// <param name="fileHash">The SHA-256 that ends the file.</param>
    public static RootSnapshot? TryLoad(string path, string expectedRootPath, out byte[]? fileHash)
    {
        fileHash = null;
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(expectedRootPath);
        try
        {
            if (!File.Exists(path)) return null;
            byte[] data = File.ReadAllBytes(path);
            if (data.Length < Magic.Length + HashLength) return null;
            var body = data.AsSpan(0, data.Length - HashLength);
            Span<byte> computed = stackalloc byte[HashLength];
            SHA256.HashData(body, computed);
            if (!computed.SequenceEqual(data.AsSpan(data.Length - HashLength))) return null;

            var reader = new Reader(body);
            if (!reader.ReadBytes(Magic.Length).SequenceEqual(Magic)) return null;
            if (reader.ReadInt32() != Version) return null;
            long ticks = reader.ReadInt64();
            if (ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks) return null;
            string rootPath = reader.ReadString();
            if (!string.Equals(rootPath, expectedRootPath, StringComparison.OrdinalIgnoreCase)) return null;
            int count = reader.ReadInt32();
            if (count < 0 || count > reader.Remaining / 9) return null;     // 9 = smallest possible entry

            var names = new string[count];
            var parents = new int[count];
            var isDir = new bool[count];
            for (int i = 0; i < count; i++)
            {
                parents[i] = reader.ReadInt32();
                isDir[i] = reader.ReadByte() != 0;
                names[i] = reader.ReadString();
            }
            if (reader.Remaining != 0) return null;
            var snapshot = new RootSnapshot(rootPath, new DateTime(ticks, DateTimeKind.Utc), names, parents, isDir);
            fileHash = computed.ToArray();
            return snapshot;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                                      or InvalidDataException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Loads a file straight into an index, without the list of names in between: at the start of the
    /// program that list would take, for a moment, more memory than the index itself. Null, never an
    /// exception, in the same cases as <see cref="TryLoad(string, string)"/>, and also when the file is not
    /// in the order of a scan: then the caller reads it the other way, which puts it in order.
    /// </summary>
    public static ArchiveIndex? TryLoadIndex(string path, string expectedRootPath, string label, out byte[]? fileHash, out DateTime scannedAtUtc)
    {
        fileHash = null;
        scannedAtUtc = default;
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(expectedRootPath);
        ArgumentException.ThrowIfNullOrEmpty(label);
        try
        {
            if (!File.Exists(path)) return null;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
            long bodyLength = file.Length - HashLength;
            if (bodyLength < Magic.Length) return null;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var reader = new StreamReader(file, hash, bodyLength);
            Span<byte> magic = stackalloc byte[4];
            reader.Read(magic);
            if (!magic.SequenceEqual(Magic)) return null;
            if (reader.ReadInt32() != Version) return null;
            long ticks = reader.ReadInt64();
            if (ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks) return null;
            var name = new char[MaxNameLength];
            int length = reader.ReadChars(name, allowEmpty: true);
            if (!name.AsSpan(0, length).Equals(expectedRootPath, StringComparison.OrdinalIgnoreCase)) return null;
            int count = reader.ReadInt32();
            if (count < 0 || count > reader.Remaining / 9) return null;

            TextNormalizer.EnsureSupported();
            var builder = new BaseBuilder(count + 1, (int)Math.Min(reader.Remaining / 2 + 64, Array.MaxLength / 2));
            builder.Add(label, -1, true);
            var isDir = new bool[count];
            var previous = new char[MaxNameLength];
            int previousLength = 0, blockParent = -1;
            var waiting = new Stack<int>();         // folders whose content has not come yet, the next one on top
            var inBlock = new List<int>();
            for (int i = 0; i < count; i++)
            {
                int parent = reader.ReadInt32();
                bool directory = reader.ReadByte() != 0;
                length = reader.ReadChars(name, allowEmpty: false);
                if (parent < -1 || parent >= i || (parent >= 0 && !isDir[parent])) return null;
                if (i == 0 ? parent != -1 : parent != blockParent)
                {
                    // The content of another folder begins: it must be the next one a scan would list.
                    for (int k = inBlock.Count - 1; k >= 0; k--) waiting.Push(inBlock[k]);
                    inBlock.Clear();
                    while (true)
                    {
                        if (!waiting.TryPop(out int next)) return null;
                        if (next == parent) break;
                    }
                    blockParent = parent;
                }
                else if (i > 0 && CompareNames(previous.AsSpan(0, previousLength), name.AsSpan(0, length)) >= 0)
                {
                    return null;
                }
                isDir[i] = directory;
                if (directory) inBlock.Add(i);
                builder.Add(name.AsSpan(0, length), parent + 1, directory);
                (previous, name) = (name, previous);
                previousLength = length;
            }
            if (reader.Remaining != 0) return null;
            byte[] computed = reader.Finish();
            Span<byte> stored = stackalloc byte[HashLength];
            file.ReadExactly(stored);
            if (!stored.SequenceEqual(computed)) return null;
            fileHash = computed;
            scannedAtUtc = new DateTime(ticks, DateTimeKind.Utc);
            return ArchiveIndex.FromBuilder(builder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                                      or InvalidDataException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>The order of <see cref="FolderTree.CompareNames"/>, on text that is not a string.</summary>
    static int CompareNames(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        int c = a.CompareTo(b, StringComparison.OrdinalIgnoreCase);
        return c != 0 ? c : a.SequenceCompareTo(b);
    }

    /// <summary>Reads the body of a file piece by piece, hashing what it reads.</summary>
    sealed class StreamReader(Stream stream, IncrementalHash hash, long length)
    {
        readonly byte[] _buffer = new byte[1 << 16];
        int _position, _filled;
        long _left = length;        // bytes of the body not yet taken from the stream

        public long Remaining => _left + _filled - _position;

        public void Read(Span<byte> into)
        {
            while (!into.IsEmpty)
            {
                if (_position == _filled)
                {
                    if (_left == 0) throw new InvalidDataException("Unexpected end of data.");
                    _filled = stream.Read(_buffer, 0, (int)Math.Min(_buffer.Length, _left));
                    if (_filled <= 0) throw new InvalidDataException("Unexpected end of data.");
                    hash.AppendData(_buffer, 0, _filled);
                    _left -= _filled;
                    _position = 0;
                }
                int n = Math.Min(into.Length, _filled - _position);
                _buffer.AsSpan(_position, n).CopyTo(into);
                _position += n;
                into = into[n..];
            }
        }

        public byte ReadByte()
        {
            Span<byte> one = stackalloc byte[1];
            Read(one);
            return one[0];
        }

        public int ReadInt32()
        {
            Span<byte> bytes = stackalloc byte[4];
            Read(bytes);
            return BinaryPrimitives.ReadInt32LittleEndian(bytes);
        }

        public long ReadInt64()
        {
            Span<byte> bytes = stackalloc byte[8];
            Read(bytes);
            return BinaryPrimitives.ReadInt64LittleEndian(bytes);
        }

        /// <summary>Reads a string into <paramref name="into"/> and returns its length.</summary>
        public int ReadChars(char[] into, bool allowEmpty)
        {
            int count = ReadInt32();
            if (count < (allowEmpty ? 0 : 1) || count > into.Length) throw new InvalidDataException("Invalid string length.");
            var bytes = MemoryMarshal.AsBytes(into.AsSpan(0, count));
            Read(bytes);
            if (!BitConverter.IsLittleEndian)
                for (int i = 0; i < count; i++) into[i] = (char)BinaryPrimitives.ReverseEndianness(into[i]);
            return count;
        }

        public byte[] Finish() => hash.GetHashAndReset();
    }

    internal sealed class HashingWriter(Stream stream, IncrementalHash hash)
    {
        readonly byte[] _buffer = new byte[1 << 16];
        int _used;

        public void Write(ReadOnlySpan<byte> bytes)
        {
            while (!bytes.IsEmpty)
            {
                if (_used == _buffer.Length) Flush();
                int n = Math.Min(bytes.Length, _buffer.Length - _used);
                bytes[..n].CopyTo(_buffer.AsSpan(_used));
                _used += n;
                bytes = bytes[n..];
            }
        }

        public void WriteByte(byte value) => Write([value]);

        public void WriteInt32(int value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
            Write(bytes);
        }

        public void WriteInt64(long value)
        {
            Span<byte> bytes = stackalloc byte[8];
            BinaryPrimitives.WriteInt64LittleEndian(bytes, value);
            Write(bytes);
        }

        public void WriteString(string value) => WriteChars(value);

        public void WriteChars(ReadOnlySpan<char> value)
        {
            WriteInt32(value.Length);
            if (BitConverter.IsLittleEndian)
            {
                Write(MemoryMarshal.AsBytes(value));
                return;
            }
            Write(Encoding.Unicode.GetBytes(value.ToString()));
        }

        public void Flush()
        {
            hash.AppendData(_buffer, 0, _used);
            stream.Write(_buffer, 0, _used);
            _used = 0;
        }
    }

    internal ref struct Reader(ReadOnlySpan<byte> data)
    {
        ReadOnlySpan<byte> _data = data;

        public readonly int Remaining => _data.Length;

        public ReadOnlySpan<byte> ReadBytes(int count)
        {
            if (count < 0 || count > _data.Length) throw new InvalidDataException("Unexpected end of data.");
            var result = _data[..count];
            _data = _data[count..];
            return result;
        }

        public byte ReadByte() => ReadBytes(1)[0];

        public int ReadInt32() => BinaryPrimitives.ReadInt32LittleEndian(ReadBytes(4));

        public long ReadInt64() => BinaryPrimitives.ReadInt64LittleEndian(ReadBytes(8));

        public string ReadString()
        {
            int length = ReadInt32();
            if (length < 0 || length > MaxNameLength) throw new InvalidDataException("Invalid string length.");
            var bytes = ReadBytes(length * 2);
            return BitConverter.IsLittleEndian
                ? new string(MemoryMarshal.Cast<byte, char>(bytes))
                : Encoding.Unicode.GetString(bytes);
        }
    }
}
