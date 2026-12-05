using System.Windows;
using System.Windows.Media;

namespace Yiye.Controls;

internal static class VisualTreeSearch
{
    public static T? Find<T>(DependencyObject root, Predicate<T> matches) where T : DependencyObject
    {
        if (root is T element && matches(element)) return element;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            if (Find(VisualTreeHelper.GetChild(root, index), matches) is { } found) return found;
        }
        return null;
    }
}
