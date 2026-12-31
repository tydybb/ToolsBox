using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ToolsBox.App.HolidayCalendar;
using ToolsBox.Core.WorkCountdown;

namespace ToolsBox.App.Tests.HolidayCalendar;

public sealed class HolidayCalendarPanelTests
{
    [Theory]
    [InlineData(false, 380)]
    [InlineData(true, 380)]
    [InlineData(false, 850)]
    [InlineData(true, 850)]
    public Task Panel_UsesThemeAndKeepsActionsWithinNarrowWidth(bool dark, int width) => WpfTestThread.RunAsync(async () =>
    {
        var service = new FakeService();
        var panel = new HolidayCalendarPanel(service, () => null, () => new DateTime(2027, 1, 1));
        var window = Host(panel, dark, width);
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Contains("2026", Find<TextBlock>(panel, "HolidayCalendarAvailable").Text);
            Assert.Contains("内置", Find<TextBlock>(panel, "HolidayCalendarSources").Text);
            foreach (string name in new[] { "HolidayCalendarYear", "HolidayCalendarUpdate", "HolidayCalendarImport" })
            {
                var element = Find<FrameworkElement>(panel, name);
                var bounds = element.TransformToAncestor(panel).TransformBounds(new Rect(element.RenderSize));
                Assert.InRange(bounds.Left, -1, panel.ActualWidth);
                Assert.InRange(bounds.Right, 0, panel.ActualWidth + 1);
                Assert.True(element.ActualHeight >= 30);
            }
            Assert.Equal(((SolidColorBrush)window.Resources["ToolboxTextBrush"]).Color,
                Assert.IsType<SolidColorBrush>(panel.Foreground).Color);
            SaveImage(panel, $"panel-{width}-{(dark ? "dark" : "light")}.png");
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task Update_ShowsProgressDisablesRepeatedActionsAndReportsImportedYear() => WpfTestThread.RunAsync(async () =>
    {
        var completion = new TaskCompletionSource<HolidayCalendarStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeService { Update = (_, _) => completion.Task };
        var panel = new HolidayCalendarPanel(service, () => null, () => new DateTime(2027, 1, 1));
        var window = Host(panel, true, 600);
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Click(panel, "HolidayCalendarUpdate");
            Assert.Equal(2027, service.RequestedYear);
            Assert.False(Find<Button>(panel, "HolidayCalendarUpdate").IsEnabled);
            Assert.False(Find<Button>(panel, "HolidayCalendarImport").IsEnabled);
            Assert.Equal(Visibility.Visible, Find<ProgressBar>(panel, "HolidayCalendarProgress").Visibility);
            completion.SetResult(AddedYear());
            await panel.CurrentOperation;
            Assert.Contains("2027", Find<TextBlock>(panel, "HolidayCalendarAvailable").Text);
            Assert.Contains("成功", Find<TextBlock>(panel, "HolidayCalendarResult").Text);
            Assert.True(Find<Button>(panel, "HolidayCalendarUpdate").IsEnabled);
            Assert.Equal(Visibility.Collapsed, Find<ProgressBar>(panel, "HolidayCalendarProgress").Visibility);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task Import_UsesSelectedFileAndFailureLeavesCurrentStatusVisible() => WpfTestThread.RunAsync(async () =>
    {
        var service = new FakeService();
        var panel = new HolidayCalendarPanel(service, () => "synthetic-2027.json", () => new DateTime(2027, 1, 1));
        var window = Host(panel, false, 600);
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Click(panel, "HolidayCalendarImport");
            await panel.CurrentOperation;
            Assert.Equal("synthetic-2027.json", service.ImportPath);
            Assert.Contains("2027", Find<TextBlock>(panel, "HolidayCalendarAvailable").Text);
            service.Update = (_, _) => throw new IOException("无法连接数据源，请稍后重试。");
            Click(panel, "HolidayCalendarUpdate");
            await panel.CurrentOperation;
            Assert.Contains("无法连接", Find<TextBlock>(panel, "HolidayCalendarResult").Text);
            Assert.Contains("2027", Find<TextBlock>(panel, "HolidayCalendarAvailable").Text);
            Assert.True(Find<Button>(panel, "HolidayCalendarUpdate").IsEnabled);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task InvalidYearDoesNotStartNetworkAndUnloadingCancelsInFlightRequest() => WpfTestThread.RunAsync(async () =>
    {
        var service = new FakeService { Update = async (_, token) => { await Task.Delay(Timeout.Infinite, token); return AddedYear(); } };
        var panel = new HolidayCalendarPanel(service, () => null, () => new DateTime(2027, 1, 1));
        var window = Host(panel, false, 600);
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Find<TextBox>(panel, "HolidayCalendarYear").Text = "abc";
            Click(panel, "HolidayCalendarUpdate");
            await panel.CurrentOperation;
            Assert.Null(service.RequestedYear);
            Assert.Contains("年份", Find<TextBlock>(panel, "HolidayCalendarResult").Text);
            Find<TextBox>(panel, "HolidayCalendarYear").Text = "2027";
            Click(panel, "HolidayCalendarUpdate");
            window.Content = null;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            await panel.CurrentOperation;
            Assert.True(service.LastToken.IsCancellationRequested);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task CancelledPanelCanBeReattachedAndUnloadedAgain() => WpfTestThread.RunAsync(async () =>
    {
        var service = new FakeService { Update = async (_, token) => { await Task.Delay(Timeout.Infinite, token); return AddedYear(); } };
        var panel = new HolidayCalendarPanel(service, () => null, () => new DateTime(2027, 1, 1));
        var window = Host(panel, false, 600);
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Click(panel, "HolidayCalendarUpdate");
            window.Content = null;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            await panel.CurrentOperation;
            window.Content = panel;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.Content = null;
            // Invoke the actual unload route directly so a broken async WPF event cannot escape the test host.
            var unload = typeof(HolidayCalendarPanel).GetMethod("OnUnloaded", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)!;
            unload.Invoke(panel, [panel, new RoutedEventArgs()]);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }
        finally { window.Close(); }
    });

    private static T Find<T>(FrameworkElement root, string name) where T : class => Assert.IsAssignableFrom<T>(root.FindName(name));
    private static void Click(FrameworkElement root, string name) => Find<Button>(root, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static Window Host(UIElement content, bool dark, int width)
    {
        var window = new Window { Content = content, Width = width + 40, Height = 500, ShowActivated = false,
            ShowInTaskbar = false, Opacity = 0, FontSize = 13 };
        window.Resources.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri($"/{typeof(App).Assembly.GetName().Name};component/Themes/ComfortControls.xaml", UriKind.Relative) });
        typeof(App).Assembly.GetType("ToolsBox.App.Infrastructure.ComfortAppearance")!
            .GetMethod("Apply")!.Invoke(null, [window, dark]);
        window.SizeToContent = SizeToContent.Height;
        return window;
    }

    private static void SaveImage(FrameworkElement element, string name)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth), (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        string directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../TestResults/holiday-calendar/preview"));
        Directory.CreateDirectory(directory);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(Path.Combine(directory, name));
        encoder.Save(output);
    }

    private static HolidayCalendarStatus Initial() => new(WorkCalendarSnapshot.BuiltIn,
        [new(2026, "软件内置", "内置", null)], []);
    private static HolidayCalendarStatus AddedYear() => new(WorkCalendarSnapshot.Create([HolidayYearData.Parse("""
        {"year":2027,"papers":["https://www.gov.cn/synthetic-test"],"days":[{"name":"元旦","date":"2027-01-01","isOffDay":true}]}
        """)]), [new(2026, "软件内置", "内置", null), new(2027, "synthetic-2027.json", "手动导入", DateTimeOffset.UtcNow)], []);

    private sealed class FakeService : IHolidayCalendarService
    {
        private HolidayCalendarStatus _status = Initial();
        public Func<int, CancellationToken, Task<HolidayCalendarStatus>>? Update;
        public int? RequestedYear;
        public string? ImportPath;
        public CancellationToken LastToken;
        public HolidayCalendarStatus LoadLocal() => _status;
        public async Task<HolidayCalendarStatus> UpdateYearAsync(int year, CancellationToken cancellationToken = default)
        {
            RequestedYear = year;
            LastToken = cancellationToken;
            return _status = Update is null ? AddedYear() : await Update(year, cancellationToken);
        }
        public Task<HolidayCalendarStatus> ImportAsync(string path, CancellationToken cancellationToken = default)
        { ImportPath = path; return Task.FromResult(_status = AddedYear()); }
    }
}
