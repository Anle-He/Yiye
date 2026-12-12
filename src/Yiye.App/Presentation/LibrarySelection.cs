using Yiye.Models;
namespace Yiye.Presentation;

public sealed class LibrarySelection
{
    private readonly HashSet<string> _selectedTagIds = [];
    public IReadOnlySet<string> SelectedTagIds => _selectedTagIds;
    public string Kind { get; private set; } = "all";
    public string Query { get; private set; } = string.Empty;
    public string SortOrder { get; private set; } = "recent";
    public string? ExpandedMonthKey { get; private set; }

    public void SetFilter(string kind, string query)
    {
        query = query.Trim();
        if (Kind != kind) _selectedTagIds.Clear();
        if (Kind != kind || Query != query) ExpandedMonthKey = null;
        Kind = kind;
        Query = query;
    }

    public void SetSortOrder(string sortOrder) => SortOrder = sortOrder == "rating" ? "rating" : "recent";

    public void Expand(string? key) => ExpandedMonthKey = key;

    public void ToggleTag(WorkTag tag)
    {
        SetFilter(tag.Kind, Query);
        if (!_selectedTagIds.Add(tag.Id)) _selectedTagIds.Remove(tag.Id);
        ExpandedMonthKey = null;
    }

    public void ClearTags()
    {
        _selectedTagIds.Clear();
        ExpandedMonthKey = null;
    }

    public void RetainTags(IEnumerable<string> activeIds) => _selectedTagIds.IntersectWith(activeIds);

    public IReadOnlyList<WorkCard> Filter(IEnumerable<MediaWork> works, bool showTagStandings = true)
    {
        var tagQuery = Query.StartsWith('#') || Query.StartsWith('＃');
        var term = tagQuery ? Query[1..].Trim() : Query;
        bool Contains(string? text) => text?.Contains(term, StringComparison.CurrentCultureIgnoreCase) == true;
        var scoped = works.Where(work =>
            (Kind == "all" || work.Kind == Kind) &&
            _selectedTagIds.All(id => work.Tags.Any(tag => tag.Id == id)));
        IReadOnlyDictionary<string, WorkTagStanding>? standings = null;
        if (showTagStandings && _selectedTagIds.Count == 1)
        {
            var cohort = scoped.ToArray();
            if (cohort.FirstOrDefault()?.Tags.FirstOrDefault(tag => _selectedTagIds.Contains(tag.Id)) is { } selectedTag)
                standings = WorkTagStanding.ForTag(selectedTag, cohort);
            scoped = cohort;
        }
        var matched = scoped.Where(work =>
            (tagQuery ? work.Tags.Any(tag => Contains(tag.Name))
                : term.Length == 0 || Contains(work.Title) || Contains(work.Subtitle) ||
                    Contains(work.Author) || work.Tags.Any(tag => Contains(tag.Name))));

        if (SortOrder == "rating")
        {
            matched = matched
                .OrderByDescending(work => work.AggregateRank.HasValue)
                .ThenByDescending(work => work.AggregateRank)
                .ThenByDescending(work => work.RatedExperienceCount)
                .ThenByDescending(work => work.LatestActivityOn)
                .ThenByDescending(work => work.CreatedAt);
        }

        return matched.Select(work => new WorkCard(work) { TagStanding = standings?.GetValueOrDefault(work.Id) }).ToArray();
    }
}
