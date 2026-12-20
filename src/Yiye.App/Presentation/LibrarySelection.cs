using Yiye.Models;

namespace Yiye.Presentation;

public sealed class LibrarySelection
{
    private readonly Dictionary<string, WorkTag> _selectedTags = [];
    public IReadOnlyCollection<string> SelectedTagIds => _selectedTags.Keys;
    public string Kind { get; private set; } = "all";
    public string Query { get; private set; } = string.Empty;
    public bool ExactAuthor { get; private set; }
    public string SortOrder { get; private set; } = "recent";
    public string? ExpandedMonthKey { get; private set; }

    public void SetFilter(string kind, string query, bool exactAuthor = false)
    {
        query = query.Trim();
        if (Kind != kind) _selectedTags.Clear();
        if (Kind != kind || Query != query || ExactAuthor != exactAuthor) ExpandedMonthKey = null;
        Kind = kind;
        Query = query;
        ExactAuthor = exactAuthor && kind == "book" && query.Length > 0;
    }

    public void SetSortOrder(string sortOrder) => SortOrder = sortOrder == "rating" ? "rating" : "recent";

    public void Expand(string? key) => ExpandedMonthKey = key;

    public void ToggleTag(WorkTag tag)
    {
        SetFilter(tag.Kind, Query, ExactAuthor);
        if (!_selectedTags.Remove(tag.Id))
        {
            // Switching levels replaces the broader or narrower filter without losing unrelated tags.
            if (tag.ParentId is { } parent) _selectedTags.Remove(parent);
            else
                foreach (var child in _selectedTags.Values.Where(item => item.ParentId == tag.Id).ToArray())
                    _selectedTags.Remove(child.Id);
            _selectedTags.Add(tag.Id, tag);
        }
        ExpandedMonthKey = null;
    }

    public void ClearTags()
    {
        _selectedTags.Clear();
        ExpandedMonthKey = null;
    }

    public void RetainTags(IEnumerable<WorkTag> activeTags)
    {
        if (_selectedTags.Count == 0) return;
        var retained = activeTags.Where(tag => _selectedTags.ContainsKey(tag.Id)).ToArray();
        _selectedTags.Clear();
        foreach (var tag in retained) _selectedTags.Add(tag.Id, tag);
        foreach (var tag in retained)
            if (tag.ParentId is { } parent) _selectedTags.Remove(parent);
    }

    public IReadOnlyList<WorkCard> Filter(IEnumerable<MediaWork> works, bool showTagStandings = true)
    {
        var scoped = Kind == "all" ? works : works.Where(work => work.Kind == Kind);
        if (_selectedTags.Count > 0)
            scoped = scoped.Where(work => _selectedTags.Values.All(tag => tag.Matches(work)));

        // Grade the whole tag cohort before narrowing search results or paginating.
        IReadOnlyDictionary<string, WorkTagStanding>? standings = null;
        if (showTagStandings && _selectedTags.Count == 1)
        {
            var cohort = scoped.ToArray();
            standings = WorkTagStanding.ForTag(_selectedTags.Values.Single(), cohort);
            scoped = cohort;
        }

        var matched = ApplyQuery(scoped);
        if (SortOrder == "rating") matched = WorkOrdering.ByRating(matched);

        return matched.Select(work => new WorkCard(work) { TagStanding = standings?.GetValueOrDefault(work.Id) }).ToArray();
    }

    private IEnumerable<MediaWork> ApplyQuery(IEnumerable<MediaWork> works)
    {
        if (Query.Length == 0) return works;
        if (ExactAuthor) return works.Where(work => work.Author?.Trim() == Query);
        var tagsOnly = Query[0] is '#' or '＃';
        var term = tagsOnly ? WorkTag.NormalizeName(Query) : Query;
        if (term.Length == 0) return [];
        bool Contains(string? text) => text?.Contains(term, StringComparison.CurrentCultureIgnoreCase) == true;

        return works.Where(work =>
            (!tagsOnly && (Contains(work.Title) || Contains(work.Subtitle) || Contains(work.Author))) ||
            work.Tags.Any(tag => Contains(tag.Name) || (tagsOnly && tag.ParentId is not null && Contains(WorkTag.NormalizeName(tag.Name)))));
    }
}
