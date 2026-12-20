using System.Globalization;
using System.Windows.Data;

namespace Yiye.Converters;

public sealed class TagNamePartConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var name = value as string ?? string.Empty;
        var slash = name.LastIndexOf('/');
        var prefix = Equals(parameter, "Prefix");
        if (slash <= 0 || slash == name.Length - 1) return prefix ? string.Empty : name;
        return prefix ? name[..slash].TrimEnd() + " / " : name[(slash + 1)..].TrimStart();
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
