using System.Windows.Controls;
using Yiye.Models;

namespace Yiye.Controls;

public sealed class TagParentPicker : ComboBox
{
    private WorkTag[] _roots = [];
    public WorkTag? SelectedParent => SelectedIndex > 0 ? _roots[SelectedIndex - 1] : null;

    public void SetChoices(IReadOnlyList<TagSummary> tags, string kind, WorkTag? editing = null)
    {
        SelectedIndex = -1;
        _roots = tags.Select(item => item.Tag)
            .Where(tag => tag.Kind == kind && tag.ParentId is null && tag.Id != editing?.Id && !tag.Name.Contains('/'))
            .ToArray();
        ItemsSource = _roots.Select(tag => tag.Name).Prepend("一级标签").ToArray();
        SelectedIndex = Array.FindIndex(_roots, tag => tag.Id == editing?.ParentId) + 1;
        IsEnabled = _roots.Length > 0 && (editing is null || !tags.Any(item => item.Tag.ParentId == editing.Id));
    }

    public string FullName(string input)
    {
        var label = WorkTag.NormalizeName(input);
        return SelectedParent is { } parent && label.Length > 0 ? $"{parent.Name}/{label}" : label;
    }
}
