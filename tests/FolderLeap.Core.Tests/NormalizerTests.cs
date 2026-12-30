namespace FolderLeap.Core.Tests;

public static class NormalizerTests
{
    public static void Register(TestRunner runner)
    {
        runner.Group("Normalization");

        runner.Test("runtime can strip diacritics", TextNormalizer.EnsureSupported);

        runner.Test("lowercase, accents, separators", () =>
        {
            Check.Equal("caffe brusa", TextNormalizer.Normalize("Caffè Brusà"));
            Check.Equal("societa servizi pdf", TextNormalizer.Normalize("Società servizi.pdf"));
            Check.Equal("rossi", TextNormalizer.Normalize("ROSSI"));
            Check.Equal("nota credito 2024 03", TextNormalizer.Normalize("Nota_credito-2024.03"));
            Check.Equal("d angelo", TextNormalizer.Normalize("D'Angelo"));
        });

        runner.Test("separators are collapsed and trimmed", () =>
        {
            Check.Equal("rossi", TextNormalizer.Normalize("  (Rossi)  "));
            Check.Equal("a b", TextNormalizer.Normalize("a -- _ b"));
            Check.Equal("", TextNormalizer.Normalize(" .-_() "));
            Check.Equal("", TextNormalizer.Normalize(""));
            Check.Equal("e a", TextNormalizer.Normalize("…è — à…"));
        });

        runner.Test("precomposed and decomposed accents are the same", () =>
            Check.Equal(TextNormalizer.Normalize("Brus\u00E0"), TextNormalizer.Normalize("Brusa\u0300")));

        runner.Test("other scripts are kept and lowercased", () =>
        {
            Check.Equal("москва", TextNormalizer.Normalize("Москва"));
            Check.Equal("αθηνα", TextNormalizer.Normalize("Αθήνα"));
            Check.Equal("東京 資料", TextNormalizer.Normalize("東京_資料"));
            Check.Equal("istanbul", TextNormalizer.Normalize("İstanbul"));
        });

        runner.Test("spacing combining marks do not split a word", () =>
        {
            // Devanagari "kaam": KA + vowel sign AA (a spacing mark) + MA
            string normalized = TextNormalizer.Normalize("\u0915\u093E\u092E");
            Check.True(!normalized.Contains(' '), "the word must stay in one piece");
        });

        runner.Test("invalid UTF-16 in a name does not throw", () =>
        {
            Check.Equal("ab cd", TextNormalizer.Normalize("ab\uD800cd"));
            Check.Equal("e x", TextNormalizer.Normalize("è\uDC00x"));
            Check.Equal("x e", TextNormalizer.Normalize("x\uD83Dè"));
            Check.Equal("a b", TextNormalizer.Normalize("a\U0001F600b"));
        });

        runner.Test("null is rejected", () =>
            Check.Throws<ArgumentNullException>(() => TextNormalizer.Normalize(null!)));
    }
}
