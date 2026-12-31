using System.Reflection;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ToolsBox.App.Tests.WorkCountdown;

public sealed class FlipCountdownClockTests
{
    [Fact]
    public Task ClockHasABindableTimeAndNoKeyboardStop() => WpfTestThread.RunAsync(() =>
    {
        Type? type = typeof(App).Assembly.GetType("ToolsBox.App.WorkCountdown.FlipCountdownClock");
        Assert.NotNull(type);
        var clock = Assert.IsAssignableFrom<Control>(Activator.CreateInstance(type!));
        Assert.Equal("--:--:--", type!.GetProperty("Text")!.GetValue(clock));
        Assert.NotNull(type.GetField("TextProperty", BindingFlags.Public | BindingFlags.Static));
        Assert.False(clock.Focusable);
        Assert.False(clock.IsTabStop);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("--:--:--")]
    [InlineData("07:00:12")]
    [InlineData("123:45:59")]
    public Task InitialOrUnloadedUpdatesStayStaticAndPreserveAllHours(string text) => WpfTestThread.RunAsync(() =>
    {
        Control clock = Create();
        Set(clock, "Text", text);
        clock.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Assert.Equal(text, Get<string>(clock, "Text"));
        Assert.False(Get<bool>(clock, "IsFlipping"));
        Assert.Equal(0, Get<int>(clock, "FlippingDigitCount"));
        Assert.True(clock.DesiredSize.Width >= 328);
        if (text.StartsWith("123", StringComparison.Ordinal)) Assert.True(clock.DesiredSize.Width > 328);
        var peer = UIElementAutomationPeer.CreatePeerForElement(clock)!;
        Assert.Contains(text, peer.GetName());
        Assert.Equal(AutomationControlType.Text, peer.GetAutomationControlType());
        return Task.CompletedTask;
    });

    [Fact]
    public Task ChangedSecondOnlyFlipsItsChangedDigitAndSameTextKeepsTheClock() => WpfTestThread.RunAsync(async () =>
    {
        Control clock = Create();
        Set(clock, "Text", "07:00:12");
        using var host = new Host(clock);
        await host.LayoutAsync();
        Assert.False(Get<bool>(clock, "IsFlipping"));
        Set(clock, "Text", "07:00:11");
        Assert.True(Get<bool>(clock, "IsFlipping"));
        Assert.Equal(1, Get<int>(clock, "FlippingDigitCount"));
        AnimationClock animation = ActiveClock(clock);
        Set(clock, "Text", "07:00:11");
        Assert.Same(animation, ActiveClock(clock));
        await CompleteAsync(clock);
        Assert.Equal("07:00:11", Get<string>(clock, "Text"));
    });

    [Fact]
    public Task CarryAndRapidUpdatesSettleOnTheLatestValueWithoutAQueue() => WpfTestThread.RunAsync(async () =>
    {
        Control clock = Create();
        Set(clock, "Text", "07:00:00");
        using var host = new Host(clock);
        await host.LayoutAsync();
        Set(clock, "Text", "06:59:59");
        Assert.Equal(5, Get<int>(clock, "FlippingDigitCount"));
        Set(clock, "Text", "06:59:58");
        Assert.Equal(1, Get<int>(clock, "FlippingDigitCount"));
        Set(clock, "Text", "06:59:57");
        await CompleteAsync(clock);
        Assert.Equal("06:59:57", Get<string>(clock, "Text"));
        Assert.Equal(0, Get<int>(clock, "FlippingDigitCount"));
    });

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public Task DisabledOrReducedMotionUsesTheLatestStaticPages(bool enabled, bool preference) => WpfTestThread.RunAsync(async () =>
    {
        Control clock = Create(() => preference);
        Set(clock, "AnimationEnabled", enabled);
        Set(clock, "Text", "07:00:12");
        using var host = new Host(clock);
        await host.LayoutAsync();
        Set(clock, "Text", "07:00:11");
        Assert.False(Get<bool>(clock, "IsFlipping"));
        Assert.Equal("07:00:11", Get<string>(clock, "Text"));
    });

    [Fact]
    public Task HidingUnloadingAndMinimizingCancelAnActiveFlip() => WpfTestThread.RunAsync(async () =>
    {
        Control clock = Create();
        Set(clock, "Text", "07:00:12");
        using var host = new Host(clock);
        await host.LayoutAsync();
        Set(clock, "Text", "07:00:11");
        host.Window.Hide();
        Assert.False(Get<bool>(clock, "IsFlipping"));
        Set(clock, "Text", "07:00:10");
        host.Window.Show();
        await host.LayoutAsync();
        Assert.False(Get<bool>(clock, "IsFlipping"));
        Set(clock, "Text", "07:00:09");
        Assert.True(Get<bool>(clock, "IsFlipping"));
        host.Window.WindowState = WindowState.Minimized;
        Assert.False(Get<bool>(clock, "IsFlipping"));
        host.Window.WindowState = WindowState.Normal;
        await host.LayoutAsync();
        Set(clock, "Text", "07:00:08");
        Assert.True(Get<bool>(clock, "IsFlipping"));
        host.Window.Content = null;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.False(Get<bool>(clock, "IsFlipping"));
        Set(clock, "Text", "07:00:07");
        host.Window.Content = clock;
        await host.LayoutAsync();
        Assert.Equal("07:00:07", Get<string>(clock, "Text"));
        Assert.False(Get<bool>(clock, "IsFlipping"));
    });

    [Fact]
    public Task ThemeChangesAndBothFlipPhasesRenderAsDifferentPageGeometry() => WpfTestThread.RunAsync(async () =>
    {
        Control clock = Create();
        Set(clock, "Text", "07:00:12");
        clock.Foreground = Brushes.CornflowerBlue;
        using var host = new Host(clock);
        await host.LayoutAsync();
        Set(clock, "IsDarkTheme", false);
        RenderTargetBitmap light = Capture(clock, "clock-light.png");
        Set(clock, "IsDarkTheme", true);
        RenderTargetBitmap dark = Capture(clock, "clock-dark.png");
        Assert.True(At(light, 10, 12).R > At(dark, 10, 12).R + 80);
        Assert.True(ChangedPixels(light, dark) > 10_000);
        Set(clock, "Text", "07:00:11");
        AnimationClock animation = ActiveClock(clock);
        animation.Controller!.Pause();
        animation.Controller.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(100), TimeSeekOrigin.BeginTime);
        clock.UpdateLayout();
        RenderTargetBitmap upper = Capture(clock, "clock-folding-upper.png");
        animation.Controller.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(330), TimeSeekOrigin.BeginTime);
        clock.UpdateLayout();
        RenderTargetBitmap lower = Capture(clock, "clock-unfolding-lower.png");
        Assert.True(ChangedPixels(dark, upper) > 100);
        Assert.True(ChangedPixels(upper, lower) > 100);
        animation.Controller.Resume();
        await CompleteAsync(clock);
        Capture(clock, "clock-settled.png");
    });

    private static Control Create(Func<bool>? preference = null)
    {
        Type? type = typeof(App).Assembly.GetType("ToolsBox.App.WorkCountdown.FlipCountdownClock");
        Assert.NotNull(type);
        return Assert.IsAssignableFrom<Control>(Activator.CreateInstance(type!, BindingFlags.NonPublic | BindingFlags.Instance,
            null, [preference ?? (() => true)], null));
    }

    private static void Set(Control clock, string name, object value) => clock.GetType().GetProperty(name)!.SetValue(clock, value);
    private static T Get<T>(Control clock, string name) => Assert.IsType<T>(clock.GetType().GetProperty(name)!.GetValue(clock));
    private static AnimationClock ActiveClock(Control clock) => Assert.IsType<AnimationClock>(clock.GetType()
        .GetField("_progressClock", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(clock));

    private static async Task CompleteAsync(Control clock)
    {
        var budget = DateTime.UtcNow.AddSeconds(3);
        while (Get<bool>(clock, "IsFlipping") && DateTime.UtcNow < budget) await Task.Delay(20);
        Assert.False(Get<bool>(clock, "IsFlipping"));
    }

    private static RenderTargetBitmap Capture(Control clock, string name)
    {
        clock.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(clock.ActualWidth), (int)Math.Ceiling(clock.ActualHeight),
            96, 96, PixelFormats.Pbgra32);
        bitmap.Render(clock);
        byte[] pixels = Pixels(bitmap);
        Assert.True(pixels.Where((_, i) => i % 4 == 3).Count(alpha => alpha > 128) > bitmap.PixelWidth * bitmap.PixelHeight / 2);
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "ToolsBox.slnx"))) directory = directory.Parent;
        Assert.NotNull(directory);
        string path = Path.Combine(directory!.FullName, "TestResults", "flip-clock");
        Directory.CreateDirectory(path);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(path, name));
        encoder.Save(file);
        return bitmap;
    }

    private static byte[] Pixels(BitmapSource bitmap)
    {
        var bytes = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(bytes, bitmap.PixelWidth * 4, 0);
        return bytes;
    }

    private static int ChangedPixels(BitmapSource left, BitmapSource right)
    {
        byte[] a = Pixels(left), b = Pixels(right);
        return Enumerable.Range(0, a.Length / 4).Count(i => Enumerable.Range(0, 4).Any(c => a[i * 4 + c] != b[i * 4 + c]));
    }

    private static Color At(BitmapSource bitmap, int x, int y)
    {
        var pixels = new byte[4];
        bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), pixels, 4, 0);
        return Color.FromArgb(pixels[3], pixels[2], pixels[1], pixels[0]);
    }

    private sealed class Host : IDisposable
    {
        public Host(Control clock)
        {
            clock.Width = 328; clock.Height = 84;
            clock.FontSize = 60;
            clock.FontFamily = new FontFamily("Consolas");
            clock.FontWeight = FontWeights.SemiBold;
            Window = new Window { Content = clock, Width = 328, Height = 84, WindowStyle = WindowStyle.None,
                FontSize = 13, FontFamily = new FontFamily("Segoe UI, Microsoft YaHei"),
                ResizeMode = ResizeMode.NoResize, ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
            Window.Show();
        }
        public Window Window { get; }
        public async Task LayoutAsync()
        {
            Window.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Window.UpdateLayout();
        }
        public void Dispose() => Window.Close();
    }
}
