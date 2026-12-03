using System.Globalization;
using System.Text;

namespace Embasic.ENote.Core.Markdown;

/// <summary>Literal, non-overlapping editor matches with stable UTF-16 offsets.</summary>
public static class MarkdownEditing
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    // Simple one-code-unit casing keeps offsets aligned with the original editor buffer.
    // No normalization, accent removal or linguistic expansions; literal search remains literal.
    private static string Fold(string value) => string.Create(value.Length, value, static (span, input) =>
    {
        for (int i = 0; i < input.Length; i++) span[i] = char.ToLower(input[i], Turkish);
    });

    public static bool Matches(string text, string query, bool matchCase) =>
        matchCase ? string.Equals(text, query, StringComparison.Ordinal) :
            string.Equals(Fold(text), Fold(query), StringComparison.Ordinal);

    public static List<int> FindMatches(string text, string query, bool matchCase)
    {
        var matches = new List<int>();
        if (query.Length == 0 || text.Length == 0) return matches;
        string haystack = matchCase ? text : Fold(text), needle = matchCase ? query : Fold(query);
        int start = 0, index;
        while ((index = haystack.IndexOf(needle, start, StringComparison.Ordinal)) >= 0)
        {
            matches.Add(index);
            start = index + needle.Length;
        }
        return matches;
    }

    public static int Find(string text, string query, int start, bool backwards, bool matchCase)
    {
        var matches = FindMatches(text, query, matchCase);
        if (matches.Count == 0) return -1;
        start = Math.Clamp(start, 0, text.Length);
        int at = matches.BinarySearch(start);
        if (at < 0) at = ~at;
        if (backwards) return matches[at == 0 ? matches.Count - 1 : at - 1];
        return matches[at == matches.Count ? 0 : at];
    }

    public static (string Text, int Count) ReplaceAll(string text, string query, string replacement, bool matchCase)
    {
        var indexes = FindMatches(text, query, matchCase);
        if (indexes.Count == 0) return (text, 0);
        long length = text.Length + (long)indexes.Count * (replacement.Length - query.Length);
        if (length > 16_000_000) throw new NotSupportedException("Bu toplu değiştirme çok büyük. Daha küçük parçalar halinde değiştirin.");
        var result = new StringBuilder((int)length);
        int start = 0;
        foreach (int at in indexes) { result.Append(text, start, at - start).Append(replacement); start = at + query.Length; }
        result.Append(text, start, text.Length - start);
        return (result.ToString(), indexes.Count);
    }
}
