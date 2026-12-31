using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ToolsBox.Core.YuYuFish;

namespace ToolsBox.App.YuYuFish;

/// <summary>Optional, locally licensed artwork. Decode once; share frozen bitmaps between frames.</summary>
public static class DarkFantasyArt
{
#if YUYUFISH_DARK_FANTASY
    public static bool IsEnabled => true;
#else
    public static bool IsEnabled => false;
#endif
    private static readonly ConcurrentDictionary<string, BitmapSource> Cache = new();
    public static ImageSource? Get(string key)
    {
        if (!IsEnabled) return null;
        return Cache.GetOrAdd(key, name =>
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri($"pack://application:,,,/{typeof(DarkFantasyArt).Assembly.GetName().Name};component/Assets/YuYuFish/DarkFantasy/{name}.png");
            image.EndInit();
            image.Freeze();
            return image;
        });
    }
    public static ImageSource? ForSlot(GearSlot slot) => Get(slot.ToString());
    public static BitmapSource? FloorCell(int column, int row)
    {
        if (!IsEnabled) return null;
        return Cache.GetOrAdd($"floor-{column}-{row}", _ =>
        {
            var image = new CroppedBitmap((BitmapSource)Get("Floor")!, new Int32Rect(column * 32, row * 32, 32, 32));
            image.Freeze();
            return image;
        });
    }
}

[MarkupExtensionReturnType(typeof(ImageSource))]
public sealed class GameArtExtension : MarkupExtension
{
    public string Key { get; set; }
    public GameArtExtension(string key) => Key = key;
    public override object? ProvideValue(IServiceProvider serviceProvider) => DarkFantasyArt.Get(Key);
}
