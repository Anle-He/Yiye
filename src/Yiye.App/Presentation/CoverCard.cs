using Yiye.Models;

namespace Yiye.Presentation;

public sealed class CoverCard(WorkCover value)
{
    public string Id => value.Id;
    public string FilePath => value.FilePath;
    public bool IsPrimary => value.SortOrder == 0;
    public string PositionLabel => IsPrimary ? "主封面" : $"第 {value.SortOrder + 1} 张";
}
