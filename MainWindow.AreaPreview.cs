using System.Windows.Media;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private bool _showingRenderedAreaPreview;

    private void SetActiveAreaPreview(ImageSource image, bool rendered = true)
    {
        _showingRenderedAreaPreview = rendered;
        if (rendered) HideMeasuredPreviewShades();
        else if (L5CurrentVideo()?.DetectedAreaValues is { } area)
        {
            ActiveAreaTopShade.Visibility = area.Top > 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            ActiveAreaBottomShade.Visibility = area.Bottom > 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            ActiveAreaLeftShade.Visibility = area.Left > 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            ActiveAreaRightShade.Visibility = area.Right > 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        }
        ActiveAreaPreviewImage.Fill = new ImageBrush(image) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Center };
        ActiveAreaPreviewImage.InvalidateVisual();
    }

    private void HideMeasuredPreviewShades()
    {
        ActiveAreaTopShade.Visibility = ActiveAreaBottomShade.Visibility =
            ActiveAreaLeftShade.Visibility = ActiveAreaRightShade.Visibility = System.Windows.Visibility.Collapsed;
    }

    private void RestoreActiveAreaPreview(string path)
    {
        var rendered = ActiveAreaPreviewService.GetEditorCompleted(path, L5CurrentVideo()?.SelectedVideoStreamIndex) ??
            (ActiveAreaPreviewService.AlwaysRender ? ActiveAreaPreviewService.GetCompleted(path) : null);
        SetActiveAreaPreview(rendered ?? ActiveAreaPreviewService.FallbackImage, rendered is not null);
    }
}