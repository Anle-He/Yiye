using System.Globalization;

namespace Yiye.Presentation;

internal static class CoverText
{
    // A word joiner prevents an isolated final character without modifying the stored title.
    public static string KeepLastPair(string title)
    {
        var elements = StringInfo.ParseCombiningCharacters(title);
        if (elements.Length < 2) return title;

        var last = elements[^1];
        return char.IsWhiteSpace(title, last) || char.IsWhiteSpace(title, elements[^2])
            ? title
            : title.Insert(last, "\u2060");
    }
}
