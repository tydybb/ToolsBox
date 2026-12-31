using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Media;

namespace ToolsBox.App.YuYuFish;

public sealed record ActorSprite(string Key, int IdleX, int Y, int RunX, int Width, int Height, double Scale);
public sealed record EffectSheet(string Key, int Width, int Height, int Columns, int Frames = 30);

/// <summary>Original licensed PNGs; frozen frames are shared, never decoded on every draw.</summary>
public static class CombatArt
{
    private static readonly ConcurrentDictionary<string, BitmapSource> Images = new();
    private static readonly ConcurrentDictionary<string, BitmapSource[]> Animations = new();
    public static ActorSprite Hero { get; } = new("hero", 128, 100, 192, 16, 28, 2);
    public static IReadOnlyDictionary<string, ActorSprite> Enemies { get; } = new Dictionary<string, ActorSprite>
    {
        ["slime"] = new("slime", 432, 376, 432, 16, 16, 2),
        ["skeleton"] = new("skeleton", 368, 88, 432, 16, 16, 2),
        ["wisp"] = new("wisp", 368, 64, 432, 16, 16, 2),
        ["warden"] = new("warden", 16, 380, 144, 32, 36, 2),
        ["abyss-flame"] = new("abyss-flame", 16, 428, 144, 32, 36, 2),
        ["abyss-frost"] = new("abyss-frost", 16, 332, 144, 32, 36, 2),
        ["abyss-void"] = new("abyss-void", 368, 225, 368, 16, 23, 3)
    };
    public static IReadOnlyDictionary<string, EffectSheet> Effects { get; } = new Dictionary<string, EffectSheet>
    {
        ["TheVortex"] = new("TheVortex", 427, 431, 6),
        ["Wheel"] = new("Wheel", 273, 273, 6),
        ["ElectricShield"] = new("ElectricShield", 265, 265, 6),
        ["Magma"] = new("Magma", 381, 186, 6),
        ["FastPixelFire"] = new("FastPixelFire", 173, 193, 6),
        ["Explosion2"] = new("Explosion2", 355, 355, 6),
        ["Impact"] = new("Impact", 291, 301, 6)
    };

    private static BitmapSource Image(string key) => Images.GetOrAdd(key, name =>
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri($"pack://application:,,,/{typeof(CombatArt).Assembly.GetName().Name};component/Assets/YuYuFish/Combat/{name}.png");
        image.EndInit();
        image.Freeze();
        return image;
    });

    private static BitmapSource Crop(string sheet, Int32Rect rect, int maxSize = 0)
    {
        var crop = new CroppedBitmap(Image(sheet), rect);
        // Cache premultiplied pixels at the displayed pixel-art scale. This avoids
        // repeatedly resampling and alpha-converting large VFX frames during combat.
        BitmapSource frame;
        if (maxSize > 0)
        {
            double scale = Math.Min(1, maxSize / (double)Math.Max(rect.Width, rect.Height));
            int width = (int)Math.Round(rect.Width * scale), height = (int)Math.Round(rect.Height * scale);
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.NearestNeighbor);
            using (var dc = visual.RenderOpen()) dc.DrawImage(crop, new Rect(0, 0, width, height));
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            frame = bitmap;
        }
        else
        {
            var converted = new FormatConvertedBitmap(crop, PixelFormats.Pbgra32, null, 0);
            int stride = rect.Width * 4;
            var pixels = new byte[stride * rect.Height];
            converted.CopyPixels(pixels, stride, 0);
            frame = BitmapSource.Create(rect.Width, rect.Height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
        }
        frame.Freeze();
        return frame;
    }

    public static int FrameIndex(double seconds, int count, double fps = 8)
    {
        if (!double.IsFinite(seconds) || seconds < 0) seconds = 0;
        return (int)(Math.Floor(seconds * fps) % count);
    }

    public static BitmapSource ActorFrame(ActorSprite sprite, bool moving, double seconds)
    {
        var frames = Animations.GetOrAdd(sprite.Key + (moving ? ":run" : ":idle"), _ =>
            Enumerable.Range(0, 4).Select(i => Crop("Characters",
                new Int32Rect((moving ? sprite.RunX : sprite.IdleX) + sprite.Width * i, sprite.Y, sprite.Width, sprite.Height))).ToArray());
        return frames[FrameIndex(seconds, 4, moving ? 10 : 6)];
    }

    public static BitmapSource Sword => Images.GetOrAdd("Sword", _ => Crop("Characters", new Int32Rect(339, 98, 10, 29)));
    public static BitmapSource HeroHurt => Images.GetOrAdd("HeroHurt", _ => Crop("Characters", new Int32Rect(256, 100, 16, 28)));

    public static BitmapSource EffectFrame(string key, double seconds)
    {
        var spec = Effects[key];
        var frames = Animations.GetOrAdd("effect:" + key, _ => Enumerable.Range(0, spec.Frames)
            .Select(i => Crop(key, new Int32Rect(i % spec.Columns * spec.Width, i / spec.Columns * spec.Height, spec.Width, spec.Height), 160)).ToArray());
        return frames[FrameIndex(seconds, spec.Frames, 30)];
    }
}
