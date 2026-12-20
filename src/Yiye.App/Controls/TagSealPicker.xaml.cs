using System.Windows.Controls;
using Yiye.Models;

namespace Yiye.Controls;

public partial class TagSealPicker : WrapPanel
{
    public TagSealPicker() => InitializeComponent();

    public TagSeal SelectedSeal
    {
        get => (TagSeal)Children.OfType<RadioButton>().Single(option => option.IsChecked == true).Tag;
        set => Children.OfType<RadioButton>().First(option => Equals(option.Tag, value)).IsChecked = true;
    }
}
