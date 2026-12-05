using Yiye.Presentation;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Yiye.Converters;
using Yiye.Data;
using Yiye.Models;

namespace Yiye;

public partial class ManageCoversWindow : Window
{
    private readonly CoverRepository _repository;
    private readonly MediaWork _work;
    private bool _busy;
    private IInputElement? _previewSource;

    public ManageCoversWindow(CoverRepository repository, MediaWork work)
    {
        _repository = repository;
        _work = work;
        InitializeComponent();
        Title = $"管理封面 · {_work.Title}";
        DataContext = this;
        Closing += (_, e) => e.Cancel = _busy;
        Loaded += async (_, _) =>
        {
            try
            {
                await ReloadAsync();
            }
            catch (Exception exception)
            {
                CoverLoadError.Text = $"无法加载封面：{exception.Message}";
                CoverLoadError.Visibility = Visibility.Visible;
                EmptyState.Visibility = Visibility.Collapsed;
                CoverScroll.Visibility = Visibility.Collapsed;
            }
        };
    }

    public bool HasChanges { get; private set; }

    public ObservableCollection<CoverCard> Covers { get; } = [];

    private async Task ReloadAsync()
    {
        Covers.Clear();
        foreach (var cover in await _repository.GetCoversAsync(_work.Id))
        {
            Covers.Add(new CoverCard(cover));
        }
        CoverLoadError.Visibility = Visibility.Collapsed;
        EmptyState.Visibility = Covers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CoverScroll.Visibility = Covers.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void AddCovers_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var dialog = new OpenFileDialog
        {
            Title = "选择封面图片",
            Filter = "图片文件|*.jpg;*.jpeg;*.png;*.bmp|JPEG 图片|*.jpg;*.jpeg|PNG 图片|*.png|BMP 图片|*.bmp",
            Multiselect = true,
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        await ExecuteAndReloadAsync(() => _repository.AddCoversAsync(_work.Id, dialog.FileNames), "无法添加封面");
    }

    private async void SetPrimary_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: CoverCard cover })
        {
            return;
        }
        await ExecuteAndReloadAsync(() => _repository.SetPrimaryCoverAsync(_work.Id, cover.Id), "无法设置主封面");
    }

    private async void MoveEarlier_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: CoverCard cover })
        {
            return;
        }
        await ExecuteAndReloadAsync(() => _repository.MoveCoverAsync(_work.Id, cover.Id, -1), "无法调整封面顺序");
    }

    private async void MoveLater_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: CoverCard cover })
        {
            return;
        }
        await ExecuteAndReloadAsync(() => _repository.MoveCoverAsync(_work.Id, cover.Id, 1), "无法调整封面顺序");
    }

    private async void DeleteCover_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: CoverCard cover })
        {
            return;
        }
        var choice = MessageBox.Show(
            $"从《{_work.Title}》移除{(cover.IsPrimary ? "主封面" : $"{cover.PositionLabel}封面")}？",
            "删除封面", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (choice != MessageBoxResult.Yes)
        {
            return;
        }
        await ExecuteAndReloadAsync(() => _repository.DeleteCoverAsync(_work.Id, cover.Id), "无法删除封面");
    }

    private void PreviewCover_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: CoverCard cover })
        {
            return;
        }

        PreviewImage.Source = new CoverImageConverter().Convert(
            cover.FilePath,
            typeof(ImageSource),
            CoverImageConverter.DefaultDecodePixelWidth,
            System.Globalization.CultureInfo.InvariantCulture) as ImageSource;
        PreviewCaptionText.Text = cover.PositionLabel;
        _previewSource = Keyboard.FocusedElement;
        GalleryBody.IsEnabled = false;
        PreviewOverlay.Visibility = Visibility.Visible;
        ClosePreviewButton.Focus();
        e.Handled = true;
    }

    private void ClosePreview_Click(object sender, RoutedEventArgs e)
    {
        PreviewOverlay.Visibility = Visibility.Collapsed;
        PreviewImage.Source = null;
        GalleryBody.IsEnabled = true;
        if (_previewSource is not null) Keyboard.Focus(_previewSource);
        _previewSource = null;
        e.Handled = true;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && PreviewOverlay.Visibility == Visibility.Visible)
        {
            ClosePreview_Click(sender, e);
        }
    }

    private void PreviewPanel_Click(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private async Task ExecuteAndReloadAsync(Func<Task> action, string errorTitle)
    {
        if (_busy) return;
        _busy = true;
        IsEnabled = false;
        try
        {
            await action();
            HasChanges = true;
            await ReloadAsync();
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, errorTitle, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsEnabled = true;
            _busy = false;
        }
    }

}
