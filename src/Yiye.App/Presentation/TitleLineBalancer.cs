using System.Globalization;
using System.Text;

namespace Yiye.Presentation;

public static class TitleLineBalancer
{
    private static readonly string[] LinkWords = ["与", "和", "及", "或", "跟", "以及", "或者"];
    private static readonly string[] AttachedParticles = ["的", "地", "得", "之"];

    public static string Balance(string text, double availableWidth, Func<string, double> measureWidth)
    {
        if (string.IsNullOrEmpty(text) || !double.IsFinite(availableWidth) || availableWidth <= 0
            || text.Contains('\n') || text.Contains('\r') || measureWidth(text) <= availableWidth)
            return text;

        var boundaries = StringInfo.ParseCombiningCharacters(text);
        var wordBoundaries = TitleWordBoundaries.Find(text);
        var bestCost = double.PositiveInfinity;
        var bestPriority = int.MaxValue;
        string? balanced = null;
        string? wordWrapped = null;
        var bestOverflowCost = double.PositiveInfinity;
        for (var index = 1; index < boundaries.Length; index++)
        {
            var first = text[..boundaries[index]].TrimEnd();
            var second = text[boundaries[index]..].TrimStart();
            if (first.Length == 0 || second.Length == 0) continue;
            var firstWidth = measureWidth(first);
            if (firstWidth > availableWidth) break;
            if (!CanBreak(first, second, char.IsWhiteSpace(text[boundaries[index] - 1])
                || char.IsWhiteSpace(text[boundaries[index]]))) continue;
            var atWordBoundary = wordBoundaries?.Contains(boundaries[index]) ?? true;
            var phraseCost = atWordBoundary && wordBoundaries is not null
                ? PhraseBreakCost(first, second, text.Length - second.Length, wordBoundaries, availableWidth)
                : 0;
            // For an overlong title, retain as much text as possible while allowing a nearby phrase break.
            var overflowCost = availableWidth - firstWidth + phraseCost;
            if (atWordBoundary && overflowCost <= bestOverflowCost)
            {
                bestOverflowCost = overflowCost;
                wordWrapped = first + "\n" + second;
            }
            var secondWidth = measureWidth(second);
            if (secondWidth > availableWidth) continue;

            var priority = atWordBoundary ? 0 : 1;
            var cost = Math.Abs(firstWidth - secondWidth)
                + (index == 1 || index == boundaries.Length - 1 ? availableWidth : 0)
                + phraseCost;
            if (priority > bestPriority || (priority == bestPriority &&
                (cost > bestCost || (cost == bestCost && firstWidth < secondWidth)))) continue;
            bestPriority = priority;
            bestCost = cost;
            balanced = first + "\n" + second;
        }

        // Longer titles fill the first line with whole words; TextBlock trims the remainder.
        return bestPriority == 0 ? balanced! : wordWrapped ?? balanced ?? text;
    }

    private static double PhraseBreakCost(string first, string second, int secondStart,
        HashSet<int> wordBoundaries, double availableWidth)
    {
        // Apply the preference only to standalone tokens, so compounds such as 宇宙共和 stay intact.
        if (LinkWords.Any(word => first.EndsWith(word, StringComparison.Ordinal)
                && wordBoundaries.Contains(first.Length - word.Length))
            || AttachedParticles.Any(word => second.StartsWith(word, StringComparison.Ordinal)
                && wordBoundaries.Contains(secondStart + word.Length)))
            return availableWidth / 2;

        var startsWithLinkWord = LinkWords.Any(word => second.StartsWith(word, StringComparison.Ordinal)
            && wordBoundaries.Contains(secondStart + word.Length));
        return startsWithLinkWord || "，、；：！？。,:;!?".Contains(first[^1]) ? -availableWidth / 6 : 0;
    }

    private static bool CanBreak(string first, string second, bool atSpace)
    {
        var before = Rune.GetRuneAt(first, StringInfo.ParseCombiningCharacters(first)[^1]);
        var after = Rune.GetRuneAt(second, 0);
        if ("（《〈“‘「『【([{\"'’".Contains(before.ToString(), StringComparison.Ordinal)
            || "，。！？；：、）》〉”’」』】)]},.!?;:%…-'’".Contains(after.ToString(), StringComparison.Ordinal))
            return false;
        return atSpace || !(IsWordCharacter(before) && IsWordCharacter(after));
    }

    private static bool IsWordCharacter(Rune value) => Rune.IsLetterOrDigit(value) && !IsEastAsian(value.Value);

    private static bool IsEastAsian(int value) => value is >= 0x2E80 and <= 0x9FFF
        or >= 0xAC00 and <= 0xD7AF or >= 0xF900 and <= 0xFAFF
        or >= 0x20000 and <= 0x323AF;
}
