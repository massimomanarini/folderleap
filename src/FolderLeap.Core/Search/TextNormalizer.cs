using System.Globalization;
using System.Text;

namespace FolderLeap.Core;

/// <summary>
/// Turns names and queries into the form that is compared: lowercase, no diacritics,
/// every run of non-alphanumeric characters collapsed into one space, no leading or trailing space.
/// </summary>
public static class TextNormalizer
{
    /// <summary>Normalizes a name or a query. "Caffè_Brusà.PDF" becomes "caffe brusa pdf".</summary>
    public static string Normalize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var buffer = new CharBuffer(text.Length);
        Append(text, ref buffer);
        return new string(buffer.Written);
    }

    /// <summary>
    /// Throws if this process cannot strip diacritics. That happens with InvariantGlobalization=true
    /// or without ICU data, and it would otherwise fail silently: "brusa" would stop finding "Brusà".
    /// </summary>
    public static void EnsureSupported()
    {
        if (Normalize("\u00C8\u00E0") != "ea")
            throw new InvalidOperationException(
                "Unicode normalization is not available: diacritics cannot be removed. " +
                "Do not enable InvariantGlobalization and make sure ICU is installed.");
    }

    /// <summary>Appends the normalized form of <paramref name="text"/> to <paramref name="buffer"/>.</summary>
    internal static void Append(string text, ref CharBuffer buffer)
    {
        if (Ascii.IsValid(text))
        {
            AppendCore(text, ref buffer, decomposed: false);
            return;
        }
        string? decomposed = Decompose(text);
        AppendCore(decomposed ?? text, ref buffer, decomposed: decomposed is not null);
    }

    /// <summary>As above, without making a string when the text is plain ASCII, which most names are.</summary>
    internal static void Append(ReadOnlySpan<char> text, ref CharBuffer buffer)
    {
        if (Ascii.IsValid(text)) AppendCore(text, ref buffer, decomposed: false);
        else Append(new string(text), ref buffer);
    }

    static void AppendCore(ReadOnlySpan<char> text, ref CharBuffer buffer, bool decomposed)
    {
        int first = buffer.Length;
        bool pendingSpace = false;
        foreach (char c in text)
        {
            char o;
            if (c < 128)
            {
                if ((uint)(c - 'a') <= 'z' - 'a' || (uint)(c - '0') <= 9) o = c;
                else if ((uint)(c - 'A') <= 'Z' - 'A') o = (char)(c | 0x20);
                else { pendingSpace = true; continue; }
            }
            else
            {
                if (decomposed)
                {
                    // All combining marks are dropped, not only the non-spacing ones:
                    // turning them into spaces would break words in several scripts.
                    var category = CharUnicodeInfo.GetUnicodeCategory(c);
                    if (category is UnicodeCategory.NonSpacingMark
                        or UnicodeCategory.SpacingCombiningMark
                        or UnicodeCategory.EnclosingMark) continue;
                }
                if (!char.IsLetterOrDigit(c)) { pendingSpace = true; continue; }
                o = char.ToLowerInvariant(c);
            }
            if (pendingSpace)
            {
                if (buffer.Length > first) buffer.Add(' ');
                pendingSpace = false;
            }
            buffer.Add(o);
        }
    }

    /// <summary>Canonical decomposition, or null when the text cannot be decomposed.</summary>
    static string? Decompose(string text)
    {
        // Windows allows file names that are not valid UTF-16 (lone surrogates),
        // and string.Normalize throws on them.
        if (!IsWellFormed(text)) text = ReplaceLoneSurrogates(text);
        try
        {
            return text.Normalize(NormalizationForm.FormD);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    static bool IsWellFormed(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (!char.IsSurrogate(c)) continue;
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) { i++; continue; }
            return false;
        }
        return true;
    }

    static string ReplaceLoneSurrogates(string text)
    {
        var chars = text.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            char c = chars[i];
            if (!char.IsSurrogate(c)) continue;
            if (char.IsHighSurrogate(c) && i + 1 < chars.Length && char.IsLowSurrogate(chars[i + 1])) { i++; continue; }
            chars[i] = ' ';
        }
        return new string(chars);
    }
}

/// <summary>Minimal growable char buffer, so that building an index does not go through intermediate strings.</summary>
internal struct CharBuffer(int capacity)
{
    char[] _items = new char[Math.Max(capacity, 16)];

    public int Length { get; private set; }

    public readonly ReadOnlySpan<char> Written => _items.AsSpan(0, Length);

    public void Clear() => Length = 0;

    public void Add(char c)
    {
        if (Length == _items.Length) Grow();
        _items[Length++] = c;
    }

    void Grow()
    {
        long wanted = Math.Max((long)_items.Length * 2, 16);
        if (wanted > Array.MaxLength) wanted = Array.MaxLength;
        if (wanted <= _items.Length) throw new InvalidOperationException("The index text is too large.");
        Array.Resize(ref _items, (int)wanted);
    }

    /// <summary>Returns the content as an exactly sized array. The buffer must not be used afterwards.</summary>
    public char[] ToArrayAndRelease()
    {
        var result = _items;
        if (result.Length != Length) Array.Resize(ref result, Length);
        _items = [];
        Length = 0;
        return result;
    }
}
