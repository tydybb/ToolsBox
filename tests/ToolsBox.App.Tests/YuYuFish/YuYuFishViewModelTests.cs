using System.Text.Json;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ToolsBox.App.Infrastructure;
using ToolsBox.App.YuYuFish;
using ToolsBox.App.Views;
using ToolsBox.Core.YuYuFish;

namespace ToolsBox.App.Tests.YuYuFish;

public sealed class YuYuFishViewModelTests
{
    [Fact]
    public Task DispatcherTimerAdvancesAndLeavingViewStopsIt() => WpfTestThread.RunAsync(async () =>
    {
        using var vm = new YuYuFishViewModel(new MemoryStore(), true);
        vm.SetActive(true);
        vm.StartNormalCommand.Execute(null);
        await Task.Delay(220);
        double elapsed = vm.Game.State.Run!.Elapsed;
        Assert.True(elapsed > 0);
        vm.SetActive(false);
        await Task.Delay(150);
        Assert.Equal(elapsed, vm.Game.State.Run.Elapsed);
        vm.SetActive(true);
        await Task.Delay(150);
        Assert.Equal(elapsed, vm.Game.State.Run.Elapsed);
        vm.PauseCommand.Execute(null);
        await Task.Delay(220);
        Assert.True(vm.Game.State.Run.Elapsed > elapsed);
    });

    [Fact]
    public Task SaveFailurePausesAndBlocksFurtherMutationsUntilRetry() => WpfTestThread.RunAsync(() =>
    {
        var store = new MemoryStore { FailSave = true };
        using var vm = new YuYuFishViewModel(store, false);
        vm.StartNormalCommand.Execute(null);
        Assert.True(vm.SaveBlocked);
        Assert.True(vm.Game.Paused);
        Assert.False(vm.PauseCommand.CanExecute(null));
        Assert.Contains("保存失败", vm.SaveStatus);
        Assert.Equal("保存受阻", vm.PauseLabel);
        Assert.Contains("保存 / 重试", vm.Status);
        Assert.Contains("保护进度", vm.PauseHint);
        store.FailSave = false;
        vm.SaveCommand.Execute(null);
        Assert.False(vm.SaveBlocked);
        Assert.True(vm.Game.Paused);
        vm.PauseCommand.Execute(null);
        Assert.False(vm.Game.Paused);
        return Task.CompletedTask;
    });

    [Fact]
    public Task ResumedAbyssIsPausedAndDoesNotChargeAgain() => WpfTestThread.RunAsync(() =>
    {
        var game = new GameEngine(8);
        game.State.Profile.Tickets = 1;
        game.Start(DungeonKind.Abyss, 1);
        var store = new MemoryStore { State = game.State };
        using var vm = new YuYuFishViewModel(store, false);
        Assert.True(vm.Game.Paused);
        Assert.Equal(0, vm.Game.State.Profile.Tickets);
        Assert.Equal(DungeonKind.Abyss, vm.Game.State.Run!.Kind);
        vm.SetActive(false);
        vm.SetActive(true);
        Assert.True(vm.Game.Paused);
        return Task.CompletedTask;
    });

    [Fact]
    public Task LoadFailureDoesNotSaveNewProfileOnDispose() => WpfTestThread.RunAsync(() =>
    {
        var store = new MemoryStore { FailLoad = true };
        using (var vm = new YuYuFishViewModel(store, false))
        {
            Assert.True(vm.SaveBlocked);
            Assert.False(vm.StartNormalCommand.CanExecute(null));
        }
        Assert.Equal(0, store.SaveCount);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(false, 740)]
    [InlineData(true, 1000)]
    public Task ViewLoadsBothThemesAndRendersBattleAndNineSlots(bool dark, int width) => WpfTestThread.RunAsync(() =>
    {
        using var vm = new YuYuFishViewModel(new MemoryStore(), false);
        var view = new YuYuFishView { DataContext = vm };
        var window = new Window { Content = view, Width = width, Height = 850 };
        window.Resources.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri($"/{typeof(App).Assembly.GetName().Name};component/Themes/ComfortControls.xaml", UriKind.Relative) });
        typeof(App).Assembly.GetType("ToolsBox.App.Infrastructure.ComfortAppearance")!
            .GetMethod("Apply", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!.Invoke(null, [window, dark]);
        try
        {
            vm.StartNormalCommand.Execute(null);
            for (int i = 0; i < 80; i++) vm.Advance(.05);
            WpfTestSnapshot.SaveWindowContent(window, width, 850, $"yuyufish-{(dark ? "dark" : "light")}.png");
            Assert.Equal(9, vm.Equipment.Count);
            Assert.NotSame(window.FindResource("ToolboxTextBrush"), view.FindResource("ToolboxTextBrush"));
            var start = FindChildren<Button>(view).Single(b => ReferenceEquals(b.Command, vm.StartNormalCommand));
            Assert.InRange(start.ActualHeight, 30, 60);
            Assert.InRange(start.ActualWidth, 80, 220);
            var battlefield = (FrameworkElement)view.FindName("Battlefield");
            Assert.True(battlefield.TranslatePoint(new Point(0, 0), view).Y < 450, "Controls must not push the battlefield below the viewport.");
            Assert.IsType<PixelBattlefield>(view.FindName("Battlefield"));
            Assert.True(((FrameworkElement)view.FindName("Battlefield")).ActualWidth > 0);
            Assert.Equal("予与鱼", ((TextBlock)view.FindName("GameTitle")).Text);
            Assert.Equal(((System.Windows.Media.SolidColorBrush)view.FindResource("ToolboxTextBrush")).Color,
                ((System.Windows.Media.SolidColorBrush)((TextBlock)view.FindName("GameTitle")).Foreground).Color);
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task MainNavigationUsesExistingStyleAndLoadsGameLazily() => WpfTestThread.RunAsync(async () =>
    {
        using var countdown = new ToolsBox.App.WorkCountdown.WorkCountdownViewModel(
            () => new DateTime(2026, 11, 4), new EmptyCountdownStore(), false);
        var window = new MainWindow(countdown, _ => { });
        try
        {
            var vm = (MainViewModel)window.DataContext;
            var game = (ToggleButton)window.FindName("YuYuFishNavigation");
            var ports = (ToggleButton)window.FindName("PortNavigation");
            Assert.Same(ports.Style, game.Style);
            Assert.False(vm.IsYuYuFishSelected);
            // Inject temporary storage before invoking the navigation command.
            typeof(MainViewModel).GetField("_yuYuFish", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .SetValue(vm, new Lazy<YuYuFishViewModel>(() => new(new MemoryStore(), false)));
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            game.Command.Execute(null);
            Assert.Same(vm.YuYuFish, vm.CurrentTool);
            Assert.True(vm.IsYuYuFishSelected);
            foreach (var size in new[] { (Width: 1280, Height: 760), (Width: 980, Height: 580) })
            {
                WpfTestSnapshot.SaveWindowContent(window, size.Width, size.Height, $"yuyufish-main-{size.Width}.png");
                var theme = (Button)window.FindName("ThemeToggleButton");
                var content = (FrameworkElement)window.Content;
                var navigation = (ScrollViewer)window.FindName("ToolNavigationScroller");
                navigation.ScrollToBottom();
                content.UpdateLayout();
                double navigationBottom = navigation.TranslatePoint(new Point(0, navigation.ActualHeight), content).Y;
                double themeTop = theme.TranslatePoint(new Point(), content).Y;
                Assert.True(navigationBottom <= themeTop, $"Navigation overlaps theme switch: {navigationBottom} > {themeTop}");
                Assert.True(game.TranslatePoint(new Point(0, game.ActualHeight), content).Y <= themeTop);
                WpfTestSnapshot.SaveWindowContent(window, size.Width, size.Height, $"yuyufish-main-{size.Width}.png");
            }
            vm.ShowPortMonitorCommand.Execute(null);
            Assert.False(vm.IsYuYuFishSelected);
        }
        finally { window.Close(); }
    });

    private static IEnumerable<T> FindChildren<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T match) yield return match;
            foreach (var nested in FindChildren<T>(child)) yield return nested;
        }
    }

    private sealed class EmptyCountdownStore : ToolsBox.App.WorkCountdown.ICountdownStateStore
    {
        public ToolsBox.App.WorkCountdown.CountdownState? Load() => null;
        public void Save(ToolsBox.App.WorkCountdown.CountdownState state) { }
        public void Clear() { }
    }

    private sealed class MemoryStore : IGameSaveStore
    {
        public string FilePath => "isolated-test-save";
        public string RecoveryMessage => "";
        public GameState? State { get; set; }
        public bool FailSave { get; set; }
        public bool FailLoad { get; set; }
        public int SaveCount { get; private set; }
        public GameState? Load() => FailLoad ? throw new InvalidDataException("synthetic corruption") : State;
        public void Save(GameState state)
        {
            if (FailSave) throw new IOException("synthetic disk failure");
            State = JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(state));
            SaveCount++;
        }
        public void Dispose() { }
    }
}
