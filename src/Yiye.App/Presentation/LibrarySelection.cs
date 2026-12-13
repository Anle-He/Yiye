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
        var scoped = Kind == "all" ? works : works.Where(work => work.Kind == Kind);
        if (_selectedTagIds.Count > 0)
            scoped = scoped.Where(work => _selectedTagIds.All(id => work.Tags.Any(tag => tag.Id == id)));

        // Grade the whole tag cohort before narrowing search results or paginating.
        IReadOnlyDictionary<string, WorkTagStanding>? standings = null;
        if (showTagStandings && _selectedTagIds.Count == 1)
        {
            var cohort = scoped.ToArray();
            var selected = cohort.FirstOrDefault()?.Tags.FirstOrDefault(tag => _selectedTagIds.Contains(tag.Id));
            if (selected is not null) standings = WorkTagStanding.ForTag(selected, cohort);
            scoped = cohort;
        }

        var matched = ApplyQuery(scoped);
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

    private IEnumerable<MediaWork> ApplyQuery(IEnumerable<MediaWork> works)
    {
        if (Query.Length == 0) return works;
        var tagsOnly = Query[0] is '#' or '＃';
        var term = tagsOnly ? Query[1..].Trim() : Query;
        bool Contains(string? text) => text?.Contains(term, StringComparison.CurrentCultureIgnoreCase) == true;

        return works.Where(work =>
            (!tagsOnly && (Contains(work.Title) || Contains(work.Subtitle) || Contains(work.Author))) ||
            work.Tags.Any(tag => Contains(tag.Name)));
    }
}
