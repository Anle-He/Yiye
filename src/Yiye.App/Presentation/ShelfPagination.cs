namespace Yiye.Presentation;

/// <summary>Slice the ordered results into full rows without changing their order.</summary>
public sealed class ShelfPagination
{
    public const double TileWidth = 118;
    public const double TileHeight = 200;
    public const double MonthWidth = 220;
    private const double RowHeight = TileHeight + 8;
    public const double MonthCardHeight = 220;
    private const double MonthHeight = MonthCardHeight + 12;

    private WorkCard[] _cards = [];
    private int _pageSize;

    public int Capacity => _pageSize;
    public int Count => _pageSize == 0 || _cards.Length == 0 ? 1 : 1 + (_cards.Length - 1) / _pageSize;
    public IReadOnlyList<WorkCard> this[int page]
    {
        get
        {
            var start = page * _pageSize;
            return new ArraySegment<WorkCard>(_cards, start, Math.Min(_pageSize, _cards.Length - start));
        }
    }

    public static int Columns(double width, double minimumWidth) => Math.Max(1, (int)(width / minimumWidth));

    public static int MonthsPerPage(double width, double height) =>
        Columns(width, MonthWidth) * Math.Max(1, (int)(height / MonthHeight));

    public void SetItems(IReadOnlyList<WorkCard> cards)
    {
        _cards = cards as WorkCard[] ?? cards.ToArray();
        _pageSize = 0;
    }

    public bool Resize(double width, double height)
    {
        var capacity = Columns(width, TileWidth) * Math.Max(1, (int)(height / RowHeight));
        if (capacity == _pageSize) return false;
        _pageSize = capacity;
        return true;
    }

    public int PageOf(string workId)
    {
        var index = Array.FindIndex(_cards, card => card.Id == workId);
        return index < 0 || _pageSize == 0 ? -1 : index / _pageSize;
    }
}
