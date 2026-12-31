using System.Text.Json;
using ToolsBox.Core.YuYuFish;

namespace ToolsBox.Core.Tests.YuYuFish;

public sealed class GameTests
{
    [Fact]
    public void CatalogCoversNineSlotsAndBothCompleteSets()
    {
        Assert.Equal(9, Enum.GetValues<GearSlot>().Length);
        foreach (var set in new[] { GearSet.Storm, GearSet.Ember })
            Assert.Equal(9, GameCatalog.Items.Where(x => x.Set == set).Select(x => x.Slot).Distinct().Count());
        Assert.Equal(9, GameCatalog.Items.Count(x => x.Epic));
        Assert.Equal(9, GameCatalog.Items.Where(x => x.Epic).Select(x => x.Effect).Distinct().Count());
    }

    [Theory]
    [InlineData(0, 0)] [InlineData(2, 0)] [InlineData(3, 1)]
    [InlineData(5, 1)] [InlineData(6, 2)] [InlineData(8, 2)] [InlineData(9, 3)]
    public void SetThresholdsRequireDistinctEquippedSlots(int count, int stage)
    {
        var game = Equipped(GearSet.Storm, count);
        Assert.Equal(stage, game.Stats.StormStage);
        Assert.Equal(count, game.State.Profile.Equipped.Values.Count(id => GameCatalog.Item(id).Set == GearSet.Storm));
    }

    [Fact]
    public void SixPlusThreeMixActivatesBothSets()
    {
        var game = Equipped(GearSet.Storm, 6);
        foreach (var gear in GameCatalog.Items.Where(x => x.Set == GearSet.Ember).Skip(6))
        { game.GrantItem(gear.Id); Assert.True(game.Equip(gear.Id)); }
        Assert.Equal(2, game.Stats.StormStage);
        Assert.Equal(1, game.Stats.EmberStage);
    }

    [Fact]
    public void AbyssRequiresTicketAndChargesExactlyOnce()
    {
        var game = new GameEngine(7);
        Assert.False(game.Start(DungeonKind.Abyss, 1));
        game.State.Profile.Tickets = 1;
        Assert.True(game.Start(DungeonKind.Abyss, 1));
        Assert.False(game.Start(DungeonKind.Abyss, 1));
        Assert.Equal(0, game.State.Profile.Tickets);
        Assert.False(game.Start(DungeonKind.Normal, 1));
    }

    [Fact]
    public void HeroMovesAttacksAndPauseFreezesWorld()
    {
        var game = new GameEngine(18);
        game.Start(DungeonKind.Normal, 1);
        var original = game.State.Run!.HeroX;
        for (int i = 0; i < 40; i++) game.Tick(.05);
        Assert.NotEqual(original, game.State.Run.HeroX);
        var snapshot = JsonSerializer.Serialize(game.State);
        game.Paused = true;
        game.Tick(1);
        Assert.Equal(snapshot, JsonSerializer.Serialize(game.State));
        game.Paused = false;
        for (int i = 0; i < 300; i++) game.Tick(.05);
        Assert.True(game.State.Profile.Kills > 0);
    }

    [Fact]
    public void RewardsBlockCombatAndCannotBeClaimedTwice()
    {
        var game = Equipped(GearSet.Storm, 9);
        game.Start(DungeonKind.Normal, 1);
        AdvanceTo(game, RunPhase.Reward);
        Assert.Equal(3, game.State.Run!.Choices.Distinct().Count());
        double time = game.State.Run.Elapsed;
        game.Tick(1);
        Assert.Equal(time, game.State.Run.Elapsed);
        var choice = game.State.Run.Choices[0];
        Assert.True(game.ChooseReward(choice));
        Assert.False(game.ChooseReward(choice));
        Assert.Single(game.State.Run.Rewards);
    }

    [Fact]
    public void FreshHeroCanFinishNormalAndEarnEquipmentAndFragments()
    {
        var game = new GameEngine(25);
        game.Start(DungeonKind.Normal, 1);
        Finish(game);
        Assert.Equal(RunPhase.Victory, game.State.Run!.Phase);
        Assert.True(game.State.Profile.Inventory.Count > 1);
        Assert.Equal(1, game.State.Profile.Fragments);
        Assert.Equal(1, game.State.Profile.Clears);
        Assert.Equal(2, game.State.Profile.UnlockedTier);
    }

    [Fact]
    public void AbyssBossDropsEpicAndCanBeRepeatedOnlyWithAnotherTicket()
    {
        var game = Equipped(GearSet.Storm, 9);
        game.State.Profile.Tickets = 1;
        game.Start(DungeonKind.Abyss, 1);
        Finish(game);
        Assert.Equal(RunPhase.Victory, game.State.Run!.Phase);
        Assert.Contains(game.State.Profile.Inventory, id => GameCatalog.Item(id).Epic);
        Assert.False(game.Start(DungeonKind.Abyss, 1));
    }

    [Fact]
    public void TicketDropHasRareDeterministicBoundaryAndPityExchange()
    {
        Assert.True(GameCatalog.DropsTicket(DungeonKind.Normal, EnemyRank.Boss, .0199));
        Assert.False(GameCatalog.DropsTicket(DungeonKind.Normal, EnemyRank.Boss, .02));
        Assert.True(GameCatalog.DropsTicket(DungeonKind.Normal, EnemyRank.Elite, .0029));
        Assert.False(GameCatalog.DropsTicket(DungeonKind.Normal, EnemyRank.Normal, 0));
        var game = new GameEngine(1);
        game.State.Profile.Fragments = 5;
        Assert.True(game.ExchangeTicket());
        Assert.False(game.ExchangeTicket());
        Assert.Equal(1, game.State.Profile.Tickets);
        Assert.Equal(0, game.State.Profile.Fragments);
    }

    [Fact]
    public void EquippedItemsCannotBeSoldAndCombatCannotChangeBuild()
    {
        var game = Equipped(GearSet.Storm, 3);
        string equipped = game.State.Profile.Equipped.Values.First();
        Assert.False(game.Salvage(equipped));
        game.Start(DungeonKind.Normal, 1);
        Assert.False(game.Unequip(GameCatalog.Item(equipped).Slot));
        Assert.False(game.Equip(equipped));
    }

    [Theory]
    [InlineData(GearSet.Storm, 3, SkillShape.Tornado)]
    [InlineData(GearSet.Storm, 6, SkillShape.TripleTornado)]
    [InlineData(GearSet.Storm, 9, SkillShape.Thunderstorm)]
    [InlineData(GearSet.Ember, 3, SkillShape.FireField)]
    [InlineData(GearSet.Ember, 6, SkillShape.FireTrail)]
    [InlineData(GearSet.Ember, 9, SkillShape.Inferno)]
    public void SetChangesActualSkillShape(GearSet set, int count, SkillShape shape)
    {
        var game = Equipped(set, count);
        game.Start(DungeonKind.Normal, 1);
        game.Tick(.05);
        Assert.Contains(game.State.Run!.Effects, x => x.Shape == shape);
        if (set == GearSet.Storm)
        {
            Assert.Equal(count >= 6 ? 3 : 1, game.State.Run.Effects.Count(x => x.Shape == shape));
            Assert.All(game.State.Run.Effects.Where(x => x.Shape == shape), x => Assert.NotEqual(0, x.Vx));
        }
    }

    [Fact]
    public void RestartingRunResetsRogueBonusesButKeepsLoot()
    {
        var game = Equipped(GearSet.Storm, 9);
        game.Start(DungeonKind.Normal, 1);
        AdvanceTo(game, RunPhase.Reward);
        game.ChooseReward(game.State.Run!.Choices[0]);
        game.Retreat();
        var items = game.State.Profile.Inventory.ToArray();
        game.Start(DungeonKind.Normal, 1);
        Assert.Empty(game.State.Run!.Rewards);
        Assert.Equal(items, game.State.Profile.Inventory);
    }

    internal static GameEngine Equipped(GearSet set, int count)
    {
        var game = new GameEngine(42);
        foreach (var gear in GameCatalog.Items.Where(x => x.Set == set).Take(count))
        { game.GrantItem(gear.Id); game.Equip(gear.Id); }
        return game;
    }

    internal static void AdvanceTo(GameEngine game, RunPhase phase)
    {
        for (int i = 0; i < 20000 && game.State.Run!.Phase == RunPhase.Fighting; i++) game.Tick(.05);
        Assert.Equal(phase, game.State.Run!.Phase);
    }

    internal static void Finish(GameEngine game)
    {
        for (int i = 0; i < 40000; i++)
        {
            var run = game.State.Run!;
            if (run.Phase is RunPhase.Victory or RunPhase.Defeat) return;
            if (run.Phase == RunPhase.Reward) game.ChooseReward(run.Choices[0]);
            game.Tick(.05);
        }
        Assert.Fail("Run did not terminate within simulated time budget.");
    }
}
