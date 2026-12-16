using Yiye.Models;

namespace Yiye.Presentation;

/// <summary>The shelf and the thoughts picker share a single list of work summaries.</summary>
public sealed class WorkCatalog
{
    private readonly List<MediaWork> _works = [];
    public IReadOnlyList<MediaWork> Works => _works;

    public MediaWork? FindDuplicate(MediaWork work) => _works.FirstOrDefault(other =>
        other.Kind == work.Kind && string.Equals(other.Title, work.Title, StringComparison.CurrentCultureIgnoreCase));

    public void Load(IEnumerable<MediaWork> orderedWorks)
    {
        _works.Clear();
        _works.AddRange(orderedWorks);
    }

    public void Update(string workId, MediaWork? current)
    {
        if (current is not null && current.Id != workId)
            throw new ArgumentException("The summary belongs to a different work.", nameof(current));

        var previous = _works.FindIndex(work => work.Id == workId);
        if (previous >= 0) _works.RemoveAt(previous);
        if (current is null) return;
        var index = _works.BinarySearch(current, WorkOrdering.Recent);
        _works.Insert(index < 0 ? ~index : index, current);
    }
}
