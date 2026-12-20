namespace Yiye.Models;

// Values are stored in tags.seal.
public enum TagSeal { Book = 0, HanGate = 1, Palace = 2, People = 3, Moon = 4, Bamboo = 5 }

public sealed record WorkTag(string Id, string Name, string Kind, TagSeal Seal = TagSeal.Book, string? ParentId = null)
{
    public string Label => ParentId is null ? Name : Name[(Name.IndexOf('/') + 1)..].TrimStart();

    public bool Matches(MediaWork work) =>
        work.Kind == Kind && work.Tags.Any(tag => tag.Id == Id || tag.ParentId == Id);

    // Older libraries allowed arbitrary names. Only an unambiguous two-part path creates a group.
    internal static string? ParentName(string name)
    {
        var slash = name.IndexOf('/');
        return slash > 0 && slash < name.Length - 1 && name.LastIndexOf('/') == slash
            ? name[..slash].TrimEnd() : null;
    }

    public static TagSeal InitialSeal(string name, string kind) => name[(name.LastIndexOf('/') + 1)..].Trim() switch
    {
        "秦汉" => TagSeal.HanGate,
        "元明清" => TagSeal.Palace,
        "社会学" => TagSeal.People,
        "小说" => TagSeal.Book,
        _ => kind == "screen" ? TagSeal.Moon : TagSeal.Book
    };

    public static string NormalizeName(string rawName)
    {
        var name = NormalizeLiteral(rawName);
        return ParentName(name) is { } parent ? parent + "/" + name[(name.IndexOf('/') + 1)..].TrimStart() : name;
    }

    internal static string NormalizeLiteral(string rawName)
    {
        var first = 0;
        while (first < rawName.Length && (char.IsWhiteSpace(rawName[first]) || rawName[first] is '#' or '＃'))
            first++;
        return string.Join(' ', rawName[first..].Normalize().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}

public sealed record TagSummary(WorkTag Tag, int WorkCount);
