using System.ComponentModel;
using Yiye.Models;

namespace Yiye.Presentation;

internal sealed class TagChoice(WorkTag tag) : INotifyPropertyChanged
{
    public WorkTag Tag { get; } = tag;
    public bool IsSelected { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;

    public void SetSelected(bool selected)
    {
        if (IsSelected == selected) return;
        IsSelected = selected;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
    }
}
