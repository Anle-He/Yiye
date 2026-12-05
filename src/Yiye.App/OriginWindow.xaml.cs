using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Yiye;

public partial class OriginWindow : Window
{
    private readonly bool _hasOrigin;

    public string? Origin { get; private set; }

    public OriginWindow(string? origin)
    {
        _hasOrigin = !string.IsNullOrWhiteSpace(origin);
        InitializeComponent();
        OriginBox.Text = origin ?? string.Empty;
        Loaded += (_, _) =>
        {
            OriginBox.Focus();
            OriginBox.CaretIndex = OriginBox.Text.Length;
        };
    }

    private void OriginBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (ClearNotice is null) return;
        ClearNotice.Visibility = _hasOrigin && string.IsNullOrWhiteSpace(OriginBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void Save_Click(object sender, RoutedEventArgs e) => Save();

    private void Save()
    {
        Origin = string.IsNullOrWhiteSpace(OriginBox.Text) ? null : OriginBox.Text;
        DialogResult = true;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control) return;
        e.Handled = true;
        Save();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
