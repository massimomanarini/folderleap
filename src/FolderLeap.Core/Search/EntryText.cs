using System.Text;

namespace FolderLeap.Core;

/// <summary>
/// Names as bytes. A name is kept twice: as it is on disk, to show it and to open the file, and in the
/// normalized form that is compared. Both are stored as UTF-8, which for the names people use takes about
/// half the room of .NET strings.
///
/// Windows allows names that are not valid Unicode (a surrogate without its pair). UTF-8 proper cannot
/// hold them, so the original name uses the same scheme extended to lone surrogates, each written as the
/// three bytes its value would take: every sequence of UTF-16 code units comes back exactly as it was.
/// </summary>
internal static class EntryText
{
    /// <summary>The most bytes <see cref="Encode"/> can write for a name of this many UTF-16 code units.</summary>
    public static int MaxEncodedLength(int chars) => chars * 3;

    /// <summary>Writes the name and returns the number of bytes written. <paramref name="to"/> must be large enough.</summary>
    public static int Encode(ReadOnlySpan<char> name, Span<byte> to)
    {
        int n = 0;
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (c < 0x80)
            {
                to[n++] = (byte)c;
            }
            else if (c < 0x800)
            {
                to[n++] = (byte)(0xC0 | (c >> 6));
                to[n++] = (byte)(0x80 | (c & 0x3F));
            }
            else if (char.IsHighSurrogate(c) && i + 1 < name.Length && char.IsLowSurrogate(name[i + 1]))
            {
                int code = char.ConvertToUtf32(c, name[++i]);
                to[n++] = (byte)(0xF0 | (code >> 18));
                to[n++] = (byte)(0x80 | ((code >> 12) & 0x3F));
                to[n++] = (byte)(0x80 | ((code >> 6) & 0x3F));
                to[n++] = (byte)(0x80 | (code & 0x3F));
            }
            else
            {
                // Also a surrogate without its pair: kept as it is.
                to[n++] = (byte)(0xE0 | (c >> 12));
                to[n++] = (byte)(0x80 | ((c >> 6) & 0x3F));
                to[n++] = (byte)(0x80 | (c & 0x3F));
            }
        }
        return n;
    }

    /// <summary>Reads back what <see cref="Encode"/> wrote. <paramref name="to"/> needs at most one char per byte.</summary>
    public static int Decode(ReadOnlySpan<byte> bytes, Span<char> to)
    {
        int n = 0;
        for (int i = 0; i < bytes.Length;)
        {
            byte b = bytes[i];
            if (b < 0x80)
            {
                to[n++] = (char)b;
                i++;
            }
            else if (b < 0xE0)
            {
                to[n++] = (char)(((b & 0x1F) << 6) | (bytes[i + 1] & 0x3F));
                i += 2;
            }
            else if (b < 0xF0)
            {
                to[n++] = (char)(((b & 0x0F) << 12) | ((bytes[i + 1] & 0x3F) << 6) | (bytes[i + 2] & 0x3F));
                i += 3;
            }
            else
            {
                int code = ((b & 0x07) << 18) | ((bytes[i + 1] & 0x3F) << 12) | ((bytes[i + 2] & 0x3F) << 6) | (bytes[i + 3] & 0x3F);
                code -= 0x10000;
                to[n++] = (char)(0xD800 + (code >> 10));
                to[n++] = (char)(0xDC00 + (code & 0x3FF));
                i += 4;
            }
        }
        return n;
    }

    public static string Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty) return "";
        if (bytes.Length <= 256)
        {
            Span<char> small = stackalloc char[bytes.Length];
            return new string(small[..Decode(bytes, small)]);
        }
        var large = new char[bytes.Length];
        return new string(large, 0, Decode(bytes, large));
    }

    /// <summary>True when the bytes are the encoded form of exactly this name.</summary>
    public static bool Equals(ReadOnlySpan<byte> bytes, ReadOnlySpan<char> name)
    {
        if (bytes.Length < name.Length || bytes.Length > name.Length * 3) return false;
        // As many bytes as characters: either the name is plain ASCII, or it is another name.
        if (bytes.Length == name.Length) return Ascii.Equals(bytes, name);
        if (bytes.Length <= 256)
        {
            Span<char> small = stackalloc char[bytes.Length];
            return small[..Decode(bytes, small)].SequenceEqual(name);
        }
        var large = new char[bytes.Length];
        return large.AsSpan(0, Decode(bytes, large)).SequenceEqual(name);
    }

    /// <summary>
    /// 64-bit set of the characters of a normalized text. If a word occurs in a name, the word's signature
    /// is a subset of the name's: a cheap test that rejects most names without comparing text.
    /// Letters and digits get their own bits; everything else shares the remaining ones.
    /// </summary>
    public static ulong Signature(ReadOnlySpan<char> normalized)
    {
        ulong set = 0;
        foreach (char c in normalized)
        {
            if (c == ' ') continue;
            int bit = (uint)(c - 'a') < 26 ? c - 'a'
                : (uint)(c - '0') < 10 ? 26 + (c - '0')
                : 36 + c % 28;
            set |= 1UL << bit;
        }
        return set;
    }

    /// <summary>The normalized text of a query word, as it is stored for names.</summary>
    public static byte[] NormalizedBytes(string normalizedWord) => Encoding.UTF8.GetBytes(normalizedWord);
}

/// <summary>Minimal growable byte buffer.</summary>
internal struct ByteBuffer(int capacity)
{
    byte[] _items = new byte[Math.Max(capacity, 16)];

    public int Length { get; private set; }

    public readonly ReadOnlySpan<byte> Written => _items.AsSpan(0, Length);

    public readonly ReadOnlySpan<byte> Slice(int from, int to) => _items.AsSpan(from, to - from);

    /// <summary>Room for <paramref name="count"/> more bytes; call <see cref="Advance"/> with the number used.</summary>
    public Span<byte> Reserve(int count)
    {
        if (Length + (long)count > _items.Length) Grow(count);
        return _items.AsSpan(Length, count);
    }

    public void Advance(int count) => Length += count;

    public void Add(ReadOnlySpan<byte> bytes)
    {
        bytes.CopyTo(Reserve(bytes.Length));
        Length += bytes.Length;
    }

    void Grow(int count)
    {
        // A large text grows by a quarter, not by doubling: the estimate it started from is close, and a
        // copy twice as large as needed would be, for a moment, as much memory as the whole index.
        long step = _items.Length < (1 << 20) ? _items.Length : _items.Length / 4;
        long wanted = Math.Max(_items.Length + step, Length + (long)count);
        if (wanted > Array.MaxLength) wanted = Array.MaxLength;
        if (wanted < Length + (long)count) throw new InvalidOperationException("The index text is too large.");
        Array.Resize(ref _items, (int)wanted);
    }

    /// <summary>
    /// Returns the content as an array. The buffer must not be used afterwards. With
    /// <paramref name="exact"/> false an array that is a little too long is handed over as it is:
    /// copying a large text to save a few bytes is not worth it.
    /// </summary>
    public byte[] ToArrayAndRelease(bool exact = true)
    {
        var result = _items;
        if (result.Length != Length && (exact || result.Length - Length > Math.Max(4096, Length / 8))) Array.Resize(ref result, Length);
        _items = [];
        Length = 0;
        return result;
    }
}
