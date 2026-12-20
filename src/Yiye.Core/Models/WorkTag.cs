namespace Yiye.Models;

public sealed record WorkTag(string Id, string Name, string Kind)
{
    public static string NormalizeName(string rawName)
    {
        var first = 0;
        while (first < rawName.Length && (char.IsWhiteSpace(rawName[first]) || rawName[first] is '#' or '＃'))
            first++;
        return string.Join(' ', rawName[first..].Normalize().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}

public sealed record TagSummary(WorkTag Tag, int WorkCount);
