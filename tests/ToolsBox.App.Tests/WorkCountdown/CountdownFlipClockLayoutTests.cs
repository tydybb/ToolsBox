using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ToolsBox.App.Views;
using ToolsBox.App.WorkCountdown;
using ToolsBox.Core.WorkCountdown;

namespace ToolsBox.App.Tests.WorkCountdown;

public sealed class CountdownFlipClockLayoutTests
{
    [Theory]
    [InlineData(640, false)]
    [InlineData(640, true)]
    [InlineData(744, false)]
    [InlineData(744, true)]
    [InlineData(1060, false)]
    [InlineData(1060, true)]
    [InlineData(1460, false)]
    [InlineData(1460, true)]
    public Task ClockIsCenteredInTheCardBetweenCopyAndMovingCompanion(int width, bool dark) => WpfTestThread.RunAsync(async () =>
    {
        using var vm = CreateModel(() => new(2026, 11, 3, 10, 0, 0));
        using var host = new Host(vm, width, dark);
        await host.LayoutAsync();
        var card = host.Find<Border>("CountdownCard");
        var clock = host.Find<FrameworkElement>("CountdownText");
        Assert.Equal("FlipCountdownClock", clock.GetType().Name);
        Assert.Equal(vm.TimerText, Read<string>(clock, "Text"));
        Assert.Equal(dark, Read<bool>(clock, "IsDarkTheme"));
        Assert.Equal(60, Assert.IsAssignableFrom<Control>(clock).FontSize);
        Assert.Equal("Consolas", Assert.IsAssignableFrom<Control>(clock).FontFamily.Source);
        var copy = host.Find<Panel>("CountdownCopyPanel");
        var area = host.Find<Grid>("CountdownCharacterArea");
        var companion = host.Find<CountdownCompanion>("CountdownCharacter");
        Rect timerBounds = Bounds(clock, card), copyBounds = Bounds(copy, card), areaBounds = Bounds(area, card);
        Assert.InRange(Math.Abs(card.ActualWidth / 2 - timerBounds.Left - timerBounds.Width / 2), 0, 1);
        Assert.InRange(Math.Abs(card.ActualHeight / 2 - timerBounds.Top - timerBounds.Height / 2), 0, 1);
        double minimumClockWidth = width >= 1000 ? 420 : width >= 740 ? 280 : 230;
        Assert.True(timerBounds.Width >= minimumClockWidth && timerBounds.Height >= 55,
            $"The clock should use its enlarged center column at width {width}: {timerBounds}.");
        Assert.True(timerBounds.Width <= 449, "Very wide windows must retain the intended 448 DIP maximum clock size.");
        Assert.True(copyBounds.Right + 7 <= timerBounds.Left, $"Copy overlaps centered timer: {copyBounds}; {timerBounds}.");
        Assert.True(timerBounds.Right + 7 <= areaBounds.Left, $"Timer overlaps companion: {timerBounds}; {areaBounds}.");
        Assert.True(area.ActualWidth >= companion.MotionGroup.ActualWidth + 60);
        Assert.True(companion.ActualHeight >= 160);
        Assert.InRange(card.ActualHeight, 160, 260);
        Assert.Equal(vm.Card.Caption, host.Find<TextBlock>("CountdownCharacterCaption").Text);
        Assert.Equal(vm.Card.Headline, host.Find<TextBlock>("FlavorText").Text);
        Assert.Equal(vm.OvertimeDurationText, host.Find<TextBlock>("OvertimeDuration").Text);
        Assert.Equal(vm.Reaction.CharacterName, companion.NameText.Text);
        SaveCard(host, card, $"card-{width}-{(dark ? "dark" : "light")}.png");
    });

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public Task CopyCentersItsActualRowsAndReducesGapsWhenMoreTextWraps(int overtime, bool dark) => WpfTestThread.RunAsync(async () =>
    {
        using var vm = new WorkCountdownViewModel(() => new(2026, 11, 3, 10, 0, 0), new EmptyStore(), false)
        { DayMode = CountdownDayMode.Workday, StartTimeText = "08:00", OvertimeText = overtime.ToString() };
        vm.StartCommand.Execute(null);
        using var host = new Host(vm, 1060, dark);
        await host.LayoutAsync();
        var copy = host.Find<Panel>("CountdownCopyPanel");
        Assert.Equal("AdaptiveCountdownCopyPanel", copy.GetType().Name);
        var card = host.Find<Border>("CountdownCard");
        Rect[] shortRows = RowBounds(copy, card);
        AssertCenteredRows(copy, card, shortRows);
        Assert.InRange(shortRows[0].Top - Bounds(copy, card).Top, 4, 20);
        Assert.InRange(Bounds(copy, card).Bottom - shortRows[^1].Bottom, 4, 20);
        double shortGap = Gaps(shortRows).Average();
        var caption = host.Find<TextBlock>("CountdownCharacterCaption");
        caption.Text = string.Concat(Enumerable.Repeat(vm.Card.Caption, 4));
        await host.LayoutAsync();
        Rect[] longRows = RowBounds(copy, card);
        AssertCenteredRows(copy, card, longRows);
        Assert.True(caption.ActualHeight > 40, "The fixture must create additional wrapped lines.");
        Assert.True(Gaps(longRows).Average() < shortGap - 1,
            "Extra wrapped text must tighten inter-row spacing rather than keep fixed large gaps.");
        Assert.All(Gaps(longRows), gap => Assert.InRange(gap, 1, 19));
        Assert.InRange(longRows[0].Top - Bounds(copy, card).Top, 4, 20);
        Assert.InRange(Bounds(copy, card).Bottom - longRows[^1].Bottom, 4, 20);
        SaveCard(host, card, $"adaptive-long-ot{overtime}-{(dark ? "dark" : "light")}.png");
    });

    [Theory]
    [InlineData("unstarted", false)]
    [InlineData("unstarted", true)]
    [InlineData("ordinary", false)]
    [InlineData("ordinary", true)]
    [InlineData("overtime", false)]
    [InlineData("overtime", true)]
    [InlineData("overdue", false)]
    [InlineData("overdue", true)]
    [InlineData("finished", false)]
    [InlineData("finished", true)]
    [InlineData("early", false)]
    [InlineData("early", true)]
    public Task CopyKeepsBalancedInsetsInEveryTaskState(string state, bool dark) => WpfTestThread.RunAsync(async () =>
    {
        DateTime now = new(2026, 11, 3, 10, 0, 0);
        using var vm = new WorkCountdownViewModel(() => now, new EmptyStore(), false)
        { DayMode = CountdownDayMode.Workday, StartTimeText = "08:00", OvertimeText = state == "overtime" ? "3" : "0" };
        if (state != "unstarted") vm.StartCommand.Execute(null);
        if (state is "overdue" or "finished") { now = vm.Schedule!.End.AddMinutes(5); vm.Refresh(); }
        if (state == "early") now = vm.Schedule!.NormalEnd!.Value.AddMinutes(-15);
        if (state is "finished" or "early") vm.FinishCommand.Execute(null);
        using var host = new Host(vm, 1060, dark);
        await host.LayoutAsync();
        var copy = host.Find<Panel>("CountdownCopyPanel");
        var card = host.Find<Border>("CountdownCard");
        Rect[] rows = RowBounds(copy, card);
        AssertCenteredRows(copy, card, rows);
        Assert.All(Gaps(rows), gap => Assert.InRange(gap, 1, 19));
        // Sparse, unstarted copy is allowed more breathing room than an active task.
        double maximumInset = state == "unstarted" ? 36 : 20;
        Assert.InRange(rows[0].Top - Bounds(copy, card).Top, 4, maximumInset);
        Assert.InRange(Bounds(copy, card).Bottom - rows[^1].Bottom, 4, maximumInset);
        SaveCard(host, card, $"adaptive-{state}-{(dark ? "dark" : "light")}.png");
    });

    [Fact]
    public Task CenteredClockPreservesOverdueFinishResetAndLiveTheme() => WpfTestThread.RunAsync(async () =>
    {
        DateTime now = new(2026, 11, 3, 10, 0, 0);
        using var vm = CreateModel(() => now);
        using var host = new Host(vm, 1060, false);
        await host.LayoutAsync();
        var clock = host.Find<Control>("CountdownText");
        Assert.Equal("FlipCountdownClock", clock.GetType().Name);
        Assert.Equal(vm.TimerText, Read<string>(clock, "Text"));
        Assert.Equal(host.Color("ToolboxAccentBrush"), Assert.IsType<SolidColorBrush>(clock.Foreground).Color);
        now = vm.Schedule!.End.AddSeconds(61);
        vm.Refresh();
        host.ApplyTheme(true);
        await host.LayoutAsync();
        Assert.True(Read<bool>(clock, "IsDarkTheme"));
        Assert.Equal("00:01:01", Read<string>(clock, "Text"));
        Assert.Equal(host.Color("ToolboxDangerTextBrush"), Assert.IsType<SolidColorBrush>(clock.Foreground).Color);
        vm.FinishCommand.Execute(null);
        await host.LayoutAsync();
        string finished = Read<string>(clock, "Text");
        Assert.Equal(host.Color("ToolboxSuccessTextBrush"), Assert.IsType<SolidColorBrush>(clock.Foreground).Color);
        now = now.AddDays(1);
        vm.Refresh();
        await host.LayoutAsync();
        Assert.Equal(finished, Read<string>(clock, "Text"));
        vm.ResetCommand.Execute(null);
        await host.LayoutAsync();
        Assert.Equal("--:--:--", Read<string>(clock, "Text"));
    });

    private static WorkCountdownViewModel CreateModel(Func<DateTime> now)
    {
        var vm = new WorkCountdownViewModel(now, new EmptyStore(), false)
        { DayMode = CountdownDayMode.Workday, StartTimeText = "08:00", OvertimeText = "3" };
        vm.StartCommand.Execute(null);
        return vm;
    }

    private static T Read<T>(object target, string name) => Assert.IsType<T>(target.GetType().GetProperty(name)!.GetValue(target));
    private static Rect Bounds(FrameworkElement element, Visual target) =>
        element.TransformToAncestor(target).TransformBounds(new Rect(element.RenderSize));

    private static Rect[] RowBounds(Panel copy, Border card) => copy.Children.OfType<FrameworkElement>()
        .Where(child => child.Visibility != Visibility.Collapsed && child.ActualHeight > 0)
        .Select(child => Bounds(child, card)).ToArray();

    private static double[] Gaps(Rect[] rows) => Enumerable.Range(1, rows.Length - 1)
        .Select(index => rows[index].Top - rows[index - 1].Bottom).ToArray();

    private static void AssertCenteredRows(Panel copy, Border card, Rect[] rows)
    {
        Assert.NotEmpty(rows);
        Rect slot = Bounds(copy, card);
        Assert.InRange(Math.Abs((rows[0].Top + rows[^1].Bottom) / 2 - (slot.Top + slot.Bottom) / 2), 0, 1);
        Assert.All(Gaps(rows), gap => Assert.True(gap >= 0, "Visible text rows must never overlap."));
        Assert.All(rows, bounds => Assert.True(bounds.Left >= slot.Left - 1 && bounds.Right <= slot.Right + 1));
    }

    private static void SaveCard(Host host, Border card, string fileName)
    {
        var parent = Assert.IsAssignableFrom<Panel>(VisualTreeHelper.GetParent(card));
        int index = parent.Children.IndexOf(card);
        Size size = card.RenderSize;
        var root = new Grid { DataContext = host.View.DataContext, Resources = host.View.Resources };
        System.Windows.Documents.TextElement.SetFontFamily(root, host.View.FontFamily);
        System.Windows.Documents.TextElement.SetFontSize(root, host.View.FontSize);
        System.Windows.Documents.TextElement.SetForeground(root, host.View.Foreground);
        parent.Children.Remove(card);
        try
        {
            root.Children.Add(card);
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
            bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
            Assert.True(pixels.Where((_, i) => i % 4 == 3).Count(value => value > 0) > bitmap.PixelWidth * bitmap.PixelHeight / 2);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            string directory = Path.Combine(RepositoryRoot(), "TestResults", "flip-clock-layout");
            Directory.CreateDirectory(directory);
            using var stream = File.Create(Path.Combine(directory, fileName));
            encoder.Save(stream);
        }
        finally { root.Children.Remove(card); parent.Children.Insert(index, card); }
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "ToolsBox.slnx"))) return directory.FullName;
        throw new DirectoryNotFoundException("Repository root was not found.");
    }

    private sealed class Host : IDisposable
    {
        private readonly MainWindow _window;
        private readonly int _width;
        public Host(WorkCountdownViewModel vm, int width, bool dark)
        {
            _width = width;
            _window = new MainWindow(vm, _ => { }, _ => { });
            View = new WorkCountdownView { Resources = _window.Resources, DataContext = vm };
            _window.Content = View;
            ApplyTheme(dark);
        }
        public WorkCountdownView View { get; }
        public T Find<T>(string name) where T : class => Assert.IsAssignableFrom<T>(View.FindName(name));
        public Color Color(string key) => Assert.IsType<SolidColorBrush>(_window.Resources[key]).Color;
        public void ApplyTheme(bool dark) => typeof(App).Assembly.GetType("ToolsBox.App.Infrastructure.ComfortAppearance", true)!
            .GetMethod("Apply", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [_window, dark]);
        public async Task LayoutAsync()
        {
            View.Measure(new Size(_width, 900));
            View.Arrange(new Rect(0, 0, _width, 900));
            View.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            View.UpdateLayout();
            Assert.False(_window.IsVisible);
        }
        public void Dispose() => _window.Close();
    }

    private sealed class EmptyStore : ICountdownStateStore
    {
        public CountdownState? Load() => null;
        public void Save(CountdownState state) { }
        public void Clear() { }
    }
}
