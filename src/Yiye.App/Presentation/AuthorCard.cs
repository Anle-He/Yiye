using System.Windows;
using System.Windows.Media;
using Yiye.Models;

namespace Yiye.Presentation;

public sealed class AuthorCard
{
    private static readonly (Brush Background, Brush Foreground, Brush Foil)[] SpinePalette =
    [
        CreateBinding("#9C442E", "#FFF7EE", "#E8B79E"),
        CreateBinding("#49322C", "#FFF4E8", "#A38377"),
        CreateBinding("#63674A", "#F7F6EC", "#C0C4A6"),
        CreateBinding("#B08256", "#FFF9F0", "#E8CCA8"),
        CreateBinding("#856054", "#FFF5ED", "#C9ABA0"),
        CreateBinding("#E7DAC9", "#3B2E28", "#C4B199"),
        CreateBinding("#DED3C3", "#40342E", "#BDB09E"),
        CreateBinding("#CFC6B8", "#4B4039", "#AEA496")
    ];

    public AuthorCard(DashboardAuthorRank value, double spineHeight = 112)
    {
        Value = value;
        SpineName = value.Author;
        SpineHeight = spineHeight;
        CompactSpineHeight = Math.Round(spineHeight * 0.9, 1);

        var binding = SpinePalette[(Math.Max(1, value.Position) - 1) % SpinePalette.Length];
        SpineBackground = binding.Background;
        SpineForeground = binding.Foreground;
        SpineFoilBrush = binding.Foil;
    }

    public DashboardAuthorRank Value { get; }
    public int Position => Value.Position;
    public string Author => Value.Author;
    public string SpineName { get; private init; }
    public double Score => Value.Score;
    public double SpineHeight { get; }
    public double CompactSpineHeight { get; }
    public double SpineWidth => 33 + Math.Min(Value.WorkCount, 3) * 2.5;
    public double CompactSpineWidth => Math.Round(SpineWidth * 0.9, 1);
    public double RotatedNameMaxWidth => Math.Max(28, SpineHeight - 38);
    public double CompactRotatedNameMaxWidth => Math.Max(24, CompactSpineHeight - 36);
    public Brush SpineBackground { get; }
    public Brush SpineForeground { get; }
    public Brush SpineFoilBrush { get; }

    public bool IsLatin => Author.Any(char.IsLetter) && Author.All(character => character <= '\u024F');
    public bool IsShortCjk => SpineName.Length is >= 1 and <= 4 && IsHanName(SpineName);
    public bool IsRotatedLabel => !IsShortCjk;
    public string SpineLabel => IsShortCjk ? string.Join("\n", SpineName.ToCharArray()) : SpineName;
    public double NameFontSize => IsShortCjk ? (SpineName.Length <= 2 ? 13 : 11.5) : 11;
    public double NameLineHeight => SpineName.Length <= 2 ? 15.5 : 13.5;

    public string WorkCountLabel => $"已评 {Value.WorkCount} 本";
    public string ScoreLabel => Score.ToString("0.0");
    public string ScoreSummary => $"{ScoreLabel} / 5.0（{WorkCountLabel}）";
    public string SpotlightSummary => SpineName == Author ? ScoreSummary : $"{Author} · {ScoreSummary}";
    public string Summary => $"{Author}\n{ScoreSummary}";

    public static IReadOnlyList<AuthorCard> CreateShelf(IEnumerable<DashboardAuthorRank> authors, int limit = 8)
    {
        var selected = authors.Take(Math.Clamp(limit, 1, 20)).ToArray();
        if (selected.Length == 0) return [];
        var minimum = selected.Min(author => author.Score);
        var maximum = selected.Max(author => author.Score);
        var range = maximum - minimum;
        var count = selected.Length;
        var spineNames = CompactNames(selected.Select(author => author.Author));

        return selected.Select((author, index) =>
        {
            var rankNorm = count <= 1 ? 1d : 1d - (double)index / (count - 1);
            var weight = range < 0.0001
                ? rankNorm
                : 0.72 * ((author.Score - minimum) / range) + 0.28 * rankNorm;
            var height = Math.Round(84 + weight * 44, 1);
            return new AuthorCard(author, height)
            {
                SpineName = spineNames[author.Author]
            };
        }).ToArray();
    }

    // Multiple works by one author can share a short name. Different authors must stay distinguishable.
    internal static Dictionary<string, string> CompactNames(IEnumerable<string> authors)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var group in authors.Distinct(StringComparer.Ordinal).GroupBy(ShortName, StringComparer.Ordinal))
        {
            var ambiguous = group.Count() > 1;
            foreach (var author in group) names[author] = ambiguous ? author : group.Key;
        }
        return names;
    }

    private static string ShortName(string author)
    {
        var parts = author.Split('·', StringSplitOptions.TrimEntries);
        return parts.Length > 1 && parts.All(IsHanName) ? parts[^1] : author;
    }

    private static bool IsHanName(string name) =>
        name.Length > 0 && name.All(character => character is >= '\u3400' and <= '\u9FFF');

    private static (Brush Background, Brush Foreground, Brush Foil) CreateBinding(string bgHex, string fgHex, string foilHex)
    {
        var baseColor = (Color)ColorConverter.ConvertFromString(bgHex);
        var highlight = Color.FromArgb(255,
            (byte)Math.Min(255, baseColor.R + 18),
            (byte)Math.Min(255, baseColor.G + 16),
            (byte)Math.Min(255, baseColor.B + 14));
        var shade = Color.FromArgb(255,
            (byte)Math.Max(0, baseColor.R - 18),
            (byte)Math.Max(0, baseColor.G - 16),
            (byte)Math.Max(0, baseColor.B - 14));

        var bg = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
            GradientStops =
            [
                new GradientStop(highlight, 0.0),
                new GradientStop(baseColor, 0.22),
                new GradientStop(baseColor, 0.85),
                new GradientStop(shade, 1.0)
            ]
        };
        bg.Freeze();

        var fg = new SolidColorBrush((Color)ColorConverter.ConvertFromString(fgHex));
        fg.Freeze();

        var foil = new SolidColorBrush((Color)ColorConverter.ConvertFromString(foilHex));
        foil.Freeze();

        return (bg, fg, foil);
    }
}
