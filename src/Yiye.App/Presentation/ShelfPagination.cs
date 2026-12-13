namespace Yiye.Presentation;

/// <summary>Book and screen groups share a page when both headers and their rows fit.</summary>
public sealed class ShelfPagination
{
    public const double TileWidth = 118;
    public const double TileHeight = 200;
    public const double MonthWidth = 220;
    private const double RowHeight = TileHeight + 8;
    public const double MonthCardHeight = 220;
    private const double MonthHeight = MonthCardHeight + 12;
    // ShelfGroupPanel uses 20 for border and padding, 32 for its heading and 12 for the gap.
    private const double GroupHeight = 64;
    private const double HorizontalInset = 28;

    private WorkCard[] _cards = [];
    private int _bookCount;
    private readonly List<ArraySegment<WorkCard>> _pages = [];
    private (int Columns, int Rows, int SharedRows) _grid;

    public int Count => Math.Max(1, _pages.Count);
    public IReadOnlyList<WorkCard> this[int page] => _pages.Count == 0 ? Array.Empty<WorkCard>() : _pages[page];

    public static int Columns(double width, double minimumWidth) => Math.Max(1, (int)(width / minimumWidth));

    public static int MonthsPerPage(double width, double height) =>
        Columns(width, MonthWidth) * Math.Max(1, (int)(height / MonthHeight));

    public void SetItems(IReadOnlyList<WorkCard> cards)
    {
        // Partition once per filter change. Resizing reuses this array and only changes slices.
        _bookCount = cards.Count(card => card.Kind == "book");
        _cards = new WorkCard[cards.Count];
        var book = 0;
        var screen = _bookCount;
        foreach (var card in cards)
            _cards[card.Kind == "book" ? book++ : screen++] = card;
        _pages.Clear();
        _grid = default;
    }

    public bool Resize(double width, double height)
    {
        var columns = Columns(width - HorizontalInset, TileWidth);
        var rows = Math.Max(1, (int)((height - GroupHeight) / RowHeight));
        var sharedRows = Math.Max(0, (int)((height - 2 * GroupHeight) / RowHeight));
        var grid = (columns, rows, sharedRows);
        if (grid == _grid) return false;
        _grid = grid;
        _pages.Clear();

        var capacity = rows * columns;
        for (var start = 0; start < _cards.Length;)
        {
            var count = Math.Min(capacity, _cards.Length - start);
            var booksLeft = _bookCount - start;
            if (booksLeft > 0 && booksLeft < count)
            {
                var bookRows = (booksLeft + columns - 1) / columns;
                var screenSlots = Math.Max(0, sharedRows - bookRows) * columns;
                count = Math.Min(count, booksLeft + screenSlots);
            }
            _pages.Add(new ArraySegment<WorkCard>(_cards, start, count));
            start += count;
        }
        return true;
    }

    public int PageOf(string workId)
    {
        var index = Array.FindIndex(_cards, card => card.Id == workId);
        return index < 0 ? -1 : _pages.FindIndex(page => page.Offset + page.Count > index);
    }
}
