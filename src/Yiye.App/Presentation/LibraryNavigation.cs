namespace Yiye;

public enum LibraryPageKind { Home, Library, Detail, Thoughts, WorkThoughts, Settings }

/// <summary>One work has two linked pages. Remember where the visit began so Back never cycles.</summary>
public sealed class LibraryNavigation
{
    private LibraryPageKind _origin = LibraryPageKind.Home;
    private double? _detailOffset;
    private double? _notesOffset;

    public LibraryPageKind Page { get; private set; } = LibraryPageKind.Home;
    public string? WorkId { get; private set; }
    public double ThoughtsListOffset { get; private set; }
    public int Version { get; private set; }

    public LibraryPageKind Section => Page == LibraryPageKind.Detail ? _origin
        : Page == LibraryPageKind.WorkThoughts ? LibraryPageKind.Thoughts : Page;

    public LibraryPageKind? BackPage => Page switch
    {
        LibraryPageKind.Detail when _origin == LibraryPageKind.Thoughts => LibraryPageKind.WorkThoughts,
        LibraryPageKind.Detail => _origin,
        LibraryPageKind.WorkThoughts when _origin == LibraryPageKind.Thoughts => LibraryPageKind.Thoughts,
        LibraryPageKind.WorkThoughts => LibraryPageKind.Detail,
        _ => null
    };

    public void ShowSection(LibraryPageKind section)
    {
        if (section is LibraryPageKind.Detail or LibraryPageKind.WorkThoughts)
            throw new ArgumentOutOfRangeException(nameof(section), "A work page requires a work ID.");

        Version++;
        Page = section;
        WorkId = null;
        _detailOffset = _notesOffset = null;
    }

    public readonly record struct Visit(int Version, double Offset, bool RestoreDetail);

    public Visit Open(LibraryPageKind page, string workId, double leavingOffset)
    {
        if (page is not (LibraryPageKind.Detail or LibraryPageKind.WorkThoughts))
            throw new ArgumentOutOfRangeException(nameof(page));
        ArgumentException.ThrowIfNullOrWhiteSpace(workId);

        if (Page == LibraryPageKind.Thoughts) ThoughtsListOffset = leavingOffset;
        if (WorkId != workId)
        {
            _detailOffset = _notesOffset = null;
            _origin = page == LibraryPageKind.WorkThoughts ? LibraryPageKind.Thoughts : Section switch
            {
                LibraryPageKind.Home => LibraryPageKind.Home,
                LibraryPageKind.Thoughts => LibraryPageKind.Thoughts,
                _ => LibraryPageKind.Library
            };
        }
        else if (Page == LibraryPageKind.Detail) _detailOffset = leavingOffset;
        else if (Page == LibraryPageKind.WorkThoughts) _notesOffset = leavingOffset;

        WorkId = workId;
        Page = page;
        var offset = page == LibraryPageKind.Detail ? _detailOffset : _notesOffset;
        return new(++Version, offset ?? 0, page == LibraryPageKind.Detail && _detailOffset.HasValue);
    }

    public bool IsCurrent(Visit visit) => visit.Version == Version;
    public void Invalidate() => Version++;
}
