using System.Collections;
using System.Resources;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using ToolsBox.App.Views;
using ToolsBox.App.YuYuFish;
using ToolsBox.Core.YuYuFish;

namespace ToolsBox.App.Tests.YuYuFish;

public sealed class DarkFantasyArtworkTests
{
    [Fact]
    public Task OptionalResourcesAreCompleteFrozenCachedAndExcludedFromPublicBuild() => WpfTestThread.RunAsync(() =>
    {
        var assembly = typeof(DarkFantasyArt).Assembly;
        using var stream = assembly.GetManifestResourceStream(assembly.GetName().Name + ".g.resources")!;
        using var reader = new ResourceReader(stream);
        var artKeys = reader.Cast<DictionaryEntry>().Select(e => (string)e.Key)
            .Where(k => k.StartsWith("assets/yuyufish/darkfantasy/")).ToArray();
        Assert.Equal(DarkFantasyArt.IsEnabled ? 31 : 0, artKeys.Length);
        foreach (var slot in Enum.GetValues<GearSlot>())
        {
            var icon = DarkFantasyArt.ForSlot(slot);
            if (!DarkFantasyArt.IsEnabled) { Assert.Null(icon); continue; }
            Assert.NotNull(icon);
            Assert.True(icon.IsFrozen);
            Assert.Same(icon, DarkFantasyArt.ForSlot(slot));
        }
        if (DarkFantasyArt.IsEnabled)
        {
            foreach (string key in new[] { "Gold", "Ticket", "Fragment", "Inventory", "Journal", "Save", "Normal", "Otherworld", "Abyss", "Skill", "Frame", "Button", "Panel", "Floor", "Gate", "Arch", "Altar", "Crystal", "Pillar", "Bones", "Book", "Candle" })
                Assert.True(((BitmapSource)DarkFantasyArt.Get(key)!).PixelWidth > 0);
            for (int y = 0; y < 3; y++)
                for (int x = 0; x < 3; x++)
                {
                    var tile = DarkFantasyArt.FloorCell(x, y)!;
                    Assert.Equal(32, tile.PixelWidth);
                    Assert.Equal(32, tile.PixelHeight);
                    Assert.True(tile.IsFrozen);
                    Assert.Same(tile, DarkFantasyArt.FloorCell(x, y));
                }
        }
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(650, 850)]
    [InlineData(1100, 950)]
    public Task CampAllDungeonsRewardsAndInventoryRenderWithoutChangingSave(int width, int height) => WpfTestThread.RunAsync(() =>
    {
        using var vm = new YuYuFishViewModel(new MemoryStore(), false);
        var view = new YuYuFishView { DataContext = vm };
        var window = new Window { Content = view };
        window.Resources.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri($"/{typeof(App).Assembly.GetName().Name};component/Themes/ComfortControls.xaml", UriKind.Relative) });
        try
        {
            WpfTestSnapshot.SaveWindowContent(window, width, height, $"dark-fantasy-camp-{width}.png");
            foreach (var kind in Enum.GetValues<DungeonKind>())
            {
                vm.Game.State.Profile.Tickets = 1;
                (kind == DungeonKind.Normal ? vm.StartNormalCommand : kind == DungeonKind.Otherworld ? vm.StartOtherworldCommand : vm.StartAbyssCommand).Execute(null);
                for (int i = 0; i < 25; i++) vm.Advance(.05);
                ((PixelBattlefield)view.FindName("Battlefield")).InvalidateVisual();
                WpfTestSnapshot.SaveWindowContent(window, width, height, $"dark-fantasy-{kind}-{width}.png");
                Assert.Equal(kind, vm.Game.State.Run!.Kind);
                vm.RetreatCommand.Execute(null);
            }
            vm.Game.State.Profile.Inventory = GameCatalog.Items.Select(i => i.Id).ToList();
            vm.SaveCommand.Execute(null);
            var tabs = FindChildren<TabControl>(view).Single();
            tabs.SelectedIndex = 1;
            ((PixelBattlefield)view.FindName("Battlefield")).InvalidateVisual();
            view.UpdateLayout();
            var scroller = FindChildren<ScrollViewer>(view).First();
            scroller.ScrollToVerticalOffset(700);
            WpfTestSnapshot.SaveWindowContent(window, width, height, $"dark-fantasy-inventory-{width}.png");
            Assert.Equal(GameCatalog.Items.Count, vm.Inventory.Count);
            Assert.All(vm.Inventory, row => Assert.Equal(DarkFantasyArt.IsEnabled, row.Icon is not null));
            tabs.SelectedIndex = 0;
            scroller.ScrollToVerticalOffset(700);
            WpfTestSnapshot.SaveWindowContent(window, width, height, $"dark-fantasy-equipment-{width}.png");
            scroller.ScrollToTop();
            vm.StartNormalCommand.Execute(null);
            vm.Game.State.Run!.Phase = RunPhase.Reward;
            vm.Game.State.Run.Choices = [RewardKind.Power, RewardKind.Vitality, RewardKind.Skill];
            vm.SaveCommand.Execute(null);
            ((PixelBattlefield)view.FindName("Battlefield")).InvalidateVisual();
            WpfTestSnapshot.SaveWindowContent(window, width, height, $"dark-fantasy-reward-{width}.png");
            Assert.Equal(3, vm.Rewards.Count);
            Assert.All(FindChildren<Button>(view), button => Assert.True(button.ActualHeight < 160));
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });

    private static IEnumerable<T> FindChildren<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T match) yield return match;
            foreach (var item in FindChildren<T>(child)) yield return item;
        }
    }
    private sealed class MemoryStore : IGameSaveStore
    {
        public string FilePath => "in-memory-artwork-validation";
        public string RecoveryMessage => "";
        public GameState? Load() => null;
        public void Save(GameState state) { }
        public void Dispose() { }
    }
}
