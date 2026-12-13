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
        var index = _works.BinarySearch(current, RecentOrder);
        _works.Insert(index < 0 ? ~index : index, current);
    }

    // BinarySearch requires the same order as WorkRepository.GetWorksAsync.
    // SQLite compares the stored ISO text, preserving each timestamp's local date and offset.
    private static readonly IComparer<MediaWork> RecentOrder = Comparer<MediaWork>.Create((a, b) =>
    {
        var dateA = a.LatestActivityOn ?? DateOnly.FromDateTime(a.CreatedAt.Date);
        var dateB = b.LatestActivityOn ?? DateOnly.FromDateTime(b.CreatedAt.Date);
        var result = dateB.CompareTo(dateA);
        if (result != 0) return result;
        result = string.CompareOrdinal(b.CreatedAt.ToString("O"), a.CreatedAt.ToString("O"));
        return result != 0 ? result : string.CompareOrdinal(a.Id, b.Id);
    });
}
