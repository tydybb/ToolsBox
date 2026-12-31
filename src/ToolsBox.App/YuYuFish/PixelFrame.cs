using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ToolsBox.App.YuYuFish;

/// <summary>Draws the supplied button as nine slices so borders stay five pixels thick.</summary>
public sealed class PixelFrame : FrameworkElement
{
    private static readonly Lazy<BitmapSource[]> Parts = new(() =>
    {
        var source = (BitmapSource)DarkFantasyArt.Get("Button")!;
        int[] x = [0, 5, source.PixelWidth - 5, source.PixelWidth];
        int[] y = [0, 5, source.PixelHeight - 5, source.PixelHeight];
        var result = new BitmapSource[9];
        for (int row = 0; row < 3; row++)
            for (int col = 0; col < 3; col++)
            {
                var part = new CroppedBitmap(source, new Int32Rect(x[col], y[row], x[col + 1] - x[col], y[row + 1] - y[row]));
                part.Freeze();
                result[row * 3 + col] = part;
            }
        return result;
    });

    public PixelFrame()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (!DarkFantasyArt.IsEnabled || ActualWidth <= 0 || ActualHeight <= 0) return;
        double border = Math.Min(5, Math.Min(ActualWidth, ActualHeight) / 2);
        double[] x = [0, border, ActualWidth - border, ActualWidth];
        double[] y = [0, border, ActualHeight - border, ActualHeight];
        for (int row = 0; row < 3; row++)
            for (int col = 0; col < 3; col++)
                dc.DrawImage(Parts.Value[row * 3 + col], new Rect(x[col], y[row], x[col + 1] - x[col], y[row + 1] - y[row]));
    }
}
