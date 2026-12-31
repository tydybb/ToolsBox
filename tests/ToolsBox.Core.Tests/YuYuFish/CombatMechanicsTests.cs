using ToolsBox.Core.YuYuFish;

namespace ToolsBox.Core.Tests.YuYuFish;

public sealed class CombatMechanicsTests
{
    [Theory]
    [InlineData(GearSlot.Weapon, SkillShape.Burst)]
    [InlineData(GearSlot.Head, SkillShape.Echo)]
    [InlineData(GearSlot.Shoulder, SkillShape.Lightning)]
    [InlineData(GearSlot.Legs, SkillShape.FireField)]
    [InlineData(GearSlot.Boots, SkillShape.Echo)]
    [InlineData(GearSlot.Ring, SkillShape.Burst)]
    public void EpicProcsCreateRealDamageEffects(GearSlot slot, SkillShape shape)
    {
        var game = Arena(slot);
        var run = game.State.Run!;
        run.Attacks = 5;
        run.Casts = 3;
        if (slot == GearSlot.Boots) { run.Travel = 99; run.Enemies[0].X = 500; run.Enemies[1].X = 550; }
        game.State.RandomState = 1; // First xorshift roll is a critical hit.
        game.Tick(.05);
        Assert.Contains(run.Effects, x => x.Shape == shape && x.Damage > 0);
    }

    [Fact]
    public void BarrierReducesIncomingDamage()
    {
        var game = Arena(GearSlot.Chest);
        var run = game.State.Run!;
        run.Health = 200;
        run.AttackCooldown = 5; run.SkillCooldown = 5;
        run.Enemies[0].Cooldown = 0;
        game.Tick(.05);
        Assert.Equal(197, run.Health, 5); // 4 damage * 0.75.
    }

    [Fact]
    public void SiphonHealsOnKill()
    {
        var game = Arena(GearSlot.Belt);
        game.State.Run!.Health = 100;
        game.State.Run.Enemies[0].Health = 1;
        game.Tick(.05);
        Assert.Equal(108, game.State.Run.Health, 5);
    }

    [Fact]
    public void RewindReducesRemainingCooldownOnKill()
    {
        var game = Arena(GearSlot.Necklace);
        game.State.Run!.SkillCooldown = 4;
        game.State.Run.Enemies[0].Health = 1;
        game.Tick(.05);
        Assert.Equal(3.15, game.State.Run.SkillCooldown, 5);
    }

    [Fact]
    public void MovingTornadoAndFireFieldInflictRepeatedDamage()
    {
        foreach (var set in new[] { GearSet.Storm, GearSet.Ember })
        {
            var game = GameTests.Equipped(set, 3);
            game.Start(DungeonKind.Normal, 1);
            var run = game.State.Run!;
            run.Enemies.Clear();
            run.Enemies.Add(Enemy(1, 180));
            run.NextEnemyId = 1;
            run.AttackCooldown = 5;
            game.Tick(.05);
            var effect = Assert.Single(run.Effects);
            double firstX = effect.X;
            double firstHealth = run.Enemies[0].Health;
            for (int i = 0; i < 9; i++) game.Tick(.05);
            Assert.True(run.Enemies[0].Health < firstHealth);
            if (set == GearSet.Storm) Assert.True(effect.X > firstX);
            else Assert.Equal(firstX, effect.X);
        }
    }

    [Fact]
    public void NinePieceStormChainsOutsideTornadoRadius()
    {
        var game = GameTests.Equipped(GearSet.Storm, 9);
        game.Start(DungeonKind.Normal, 1);
        var run = game.State.Run!;
        run.Enemies = [Enemy(1, 160), Enemy(2, 500)];
        run.NextEnemyId = 2;
        game.Tick(.05);
        game.Tick(.05);
        Assert.True(run.Enemies[1].Health < 10000);
    }

    [Fact]
    public void FreshHeroCanClearTwentyDifferentNormalSeeds()
    {
        for (uint seed = 1; seed <= 20; seed++)
        {
            var game = new GameEngine(seed);
            game.Start(DungeonKind.Normal, 1);
            GameTests.Finish(game);
            Assert.True(game.State.Run!.Phase == RunPhase.Victory, $"Starter lost at seed {seed}");
        }
    }

    [Fact]
    public void EarnedGearAndFragmentsLeadFromNormalToAbyssWithoutInjectedItems()
    {
        var game = new GameEngine(17);
        for (int run = 0; run < 5; run++)
        {
            Assert.True(game.Start(DungeonKind.Normal, 1));
            GameTests.Finish(game);
            Assert.Equal(RunPhase.Victory, game.State.Run!.Phase);
            foreach (var id in game.State.Profile.Inventory.ToArray()) game.Equip(id);
            while (game.Train()) { }
        }
        Assert.True(game.ExchangeTicket());
        for (int run = 0; run < 10; run++)
        {
            Assert.True(game.Start(DungeonKind.Otherworld, 1));
            GameTests.Finish(game);
            Assert.Equal(RunPhase.Victory, game.State.Run!.Phase);
            foreach (var id in game.State.Profile.Inventory.Where(x => GameCatalog.Item(x).Set == GearSet.Storm).ToArray()) game.Equip(id);
            while (game.Train()) { }
        }
        Assert.True(game.Stats.StormStage >= 1);
        Assert.True(game.Start(DungeonKind.Abyss, 1));
        GameTests.Finish(game);
        Assert.Equal(RunPhase.Victory, game.State.Run!.Phase);
        Assert.Contains(game.State.Profile.Inventory, x => GameCatalog.Item(x).Epic);
    }

    private static GameEngine Arena(GearSlot slot)
    {
        var game = new GameEngine(1);
        game.GrantItem("epic-" + slot); game.Equip("epic-" + slot);
        game.Start(DungeonKind.Normal, 1);
        game.State.Run!.Enemies = [Enemy(1, 160), Enemy(2, 300)];
        game.State.Run.NextEnemyId = 2;
        return game;
    }

    private static EnemyState Enemy(int id, double x) => new()
    { Id = id, X = x, Y = 180, Health = 10000, MaxHealth = 10000, Damage = 4, Speed = 0, Cooldown = 10, DefinitionId = "slime" };
}
