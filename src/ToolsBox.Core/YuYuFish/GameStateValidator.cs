namespace ToolsBox.Core.YuYuFish;

internal static class GameStateValidator
{
    public static void Validate(GameState state)
    {
        void Require(bool condition) { if (!condition) throw new InvalidDataException("存档包含无效游戏数据；未覆盖原文件。"); }
        bool Number(double value, double min, double max) => double.IsFinite(value) && value >= min && value <= max;
        Require(state.Version == 1 && state.RandomState != 0);
        var p = state.Profile;
        Require(p is not null && state.Journal is not null);
        if (p is null || state.Journal is null) return;
        Require(Number(p.Gold, 0, 1_000_000) && Number(p.Tickets, 0, 10000) && Number(p.Fragments, 0, 10000) &&
            Number(p.Training, 0, 30) && Number(p.UnlockedTier, 1, 20) && Number(p.Kills, 0, 1_000_000) && Number(p.Clears, 0, 1_000_000));
        Require(p.Inventory is not null && p.Equipped is not null);
        if (p.Inventory is null || p.Equipped is null) return;
        Require(p.Inventory.Count <= GameCatalog.Items.Count && p.Inventory.Distinct().Count() == p.Inventory.Count &&
            p.Inventory.All(id => GameCatalog.Items.Any(x => x.Id == id)));
        Require(p.Equipped.Count <= 9 && p.Equipped.All(pair => Enum.IsDefined(pair.Key) && p.Inventory.Contains(pair.Value) && GameCatalog.Item(pair.Value).Slot == pair.Key));
        Require(state.Journal.Count <= 40 && state.Journal.All(x => x is not null && x.Length <= 500));
        var run = state.Run;
        if (run is null) return;
        Require(Enum.IsDefined(run.Kind) && Enum.IsDefined(run.Phase) && run.TargetSet is GearSet.Storm or GearSet.Ember);
        Require(Number(run.Tier, 1, p.UnlockedTier) && Number(run.Wave, 1, GameCatalog.WaveCount(run.Kind)) &&
            Number(run.HeroX, 0, 700) && Number(run.HeroY, 0, 360) && Number(run.Health, 0, 100000) && Number(run.Elapsed, 0, 1e9));
        Require(Number(run.AttackCooldown, -1e9, 10) && Number(run.SkillCooldown, -1e9, 10) &&
            Number(run.ProcCooldown, -1e9, 10) && Number(run.Travel, 0, 1e9) && Number(run.Attacks, 0, 10000000) &&
            Number(run.Casts, 0, 10000000) && Number(run.NextEnemyId, 0, 1000));
        Require(run.Enemies is not null && run.Effects is not null && run.Choices is not null && run.Rewards is not null);
        if (run.Enemies is null || run.Effects is null || run.Choices is null || run.Rewards is null) return;
        Require(run.Enemies.Count <= 20 && run.Effects.Count <= 80 && run.Rewards.Count <= 2);
        Require(run.Rewards.All(Enum.IsDefined) && run.Choices.All(Enum.IsDefined) && run.Choices.Distinct().Count() == run.Choices.Count);
        Require(run.Phase == RunPhase.Reward ? run.Choices.Count == 3 && run.Enemies.Count == 0 && run.Wave % 2 == 0 && run.Wave < GameCatalog.WaveCount(run.Kind) : run.Choices.Count == 0);
        Require(run.Enemies.Select(x => x?.Id).Distinct().Count() == run.Enemies.Count);
        foreach (var e in run.Enemies)
        {
            Require(e is not null);
            if (e is null) return;
            Require(GameCatalog.Enemies.Any(x => x.Id == e.DefinitionId) && Enum.IsDefined(e.Rank) && Number(e.Id, 1, run.NextEnemyId));
            Require(Number(e.X, 0, 700) && Number(e.Y, 0, 360) && Number(e.Health, 0, e.MaxHealth) && Number(e.MaxHealth, 1, 100000) &&
                Number(e.Damage, 0, 10000) && Number(e.Speed, 0, 500) && Number(e.Cooldown, -1e9, 10) &&
                Number(e.SpecialCooldown, -1e9, 10) && Number(e.Telegraph, -.1, 2) && Number(e.TargetX, 0, 700) && Number(e.TargetY, 0, 360));
        }
        foreach (var e in run.Effects)
        {
            Require(e is not null);
            if (e is null) return;
            Require(Enum.IsDefined(e.Shape) && Number(e.X, -100, 800) && Number(e.Y, -100, 460) && Number(e.Vx, -500, 500) &&
                Number(e.Vy, -500, 500) && Number(e.Radius, 1, 200) && Number(e.Damage, 0, 100000) && Number(e.Remaining, 0, 10) &&
                Number(e.Pulse, -.1, 1) && Number(e.Delay, -.1, 2));
        }
    }
}
