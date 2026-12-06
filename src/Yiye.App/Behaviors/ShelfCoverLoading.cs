using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Yiye.Converters;

namespace Yiye.Behaviors;

public static class ShelfCoverLoading
{
    public static readonly DependencyProperty PathProperty = DependencyProperty.RegisterAttached(
        "Path", typeof(string), typeof(ShelfCoverLoading), new PropertyMetadata(null, CoverChanged));
    public static readonly DependencyProperty DecodePixelWidthProperty = DependencyProperty.RegisterAttached(
        "DecodePixelWidth", typeof(int), typeof(ShelfCoverLoading),
        new PropertyMetadata(CoverImageConverter.ShelfDecodePixelWidth, CoverChanged), value => (int)value > 0);
    private static readonly DependencyPropertyKey IsPendingPropertyKey = DependencyProperty.RegisterAttachedReadOnly(
        "IsPending", typeof(bool), typeof(ShelfCoverLoading), new PropertyMetadata(false));
    public static readonly DependencyProperty IsPendingProperty = IsPendingPropertyKey.DependencyProperty;
    private static readonly DependencyProperty RequestProperty = DependencyProperty.RegisterAttached(
        "Request", typeof(CancellationTokenSource), typeof(ShelfCoverLoading));

    public static string? GetPath(DependencyObject element) => (string?)element.GetValue(PathProperty);
    public static void SetPath(DependencyObject element, string? value) => element.SetValue(PathProperty, value);
    public static int GetDecodePixelWidth(DependencyObject element) => (int)element.GetValue(DecodePixelWidthProperty);
    public static void SetDecodePixelWidth(DependencyObject element, int value) => element.SetValue(DecodePixelWidthProperty, value);
    public static bool GetIsPending(DependencyObject element) => (bool)element.GetValue(IsPendingProperty);

    private static void CoverChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not Image image) return;
        Cancel(image);
        image.Source = null;
        image.IsVisibleChanged -= VisibilityChanged;
        var hasPath = !string.IsNullOrWhiteSpace(GetPath(image));
        image.SetValue(IsPendingPropertyKey, hasPath);
        if (hasPath)
        {
            image.IsVisibleChanged += VisibilityChanged;
            LoadWhenVisible(image);
        }
    }

    private static void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not Image image) return;
        if (image.IsVisible) LoadWhenVisible(image);
        else Cancel(image);
    }

    private static void Cancel(Image image)
    {
        if (image.GetValue(RequestProperty) is not CancellationTokenSource request) return;
        image.ClearValue(RequestProperty);
        request.Cancel();
    }

    private static void LoadWhenVisible(Image image)
    {
        if (!image.IsVisible || image.Source is not null || image.GetValue(RequestProperty) is not null || GetPath(image) is not { } path)
            return;

        var request = new CancellationTokenSource();
        image.SetValue(IsPendingPropertyKey, true);
        image.SetValue(RequestProperty, request);
        var width = GetDecodePixelWidth(image);
        _ = image.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Decode(image, path, width, request));
    }

    private static async void Decode(Image image, string path, int width, CancellationTokenSource request)
    {
        using var requestScope = request;
        try
        {
            var cover = await CoverImageConverter.LoadShelfAsync(path, width, request.Token);
            if (!request.IsCancellationRequested) image.Source = cover;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(image.GetValue(RequestProperty), request))
            {
                image.ClearValue(RequestProperty);
                image.SetValue(IsPendingPropertyKey, false);
            }
        }
    }
}
