namespace ToolsBox.Core.YuYuFish;

/// <summary>Deterministic fixed-step simulation; no UI, clock, disk or network dependency.</summary>
public sealed partial class GameEngine
{
    public GameState State { get; }
    public bool Paused { get; set; }
    public long Revision { get; private set; }
    public bool CanManage => State.Run is null || State.Run.Phase is RunPhase.Victory or RunPhase.Defeat;

    public GameEngine(uint seed = 0) : this(new GameState { RandomState = seed == 0 ? (uint)Random.Shared.Next(1, int.MaxValue) : seed }) { }
    public GameEngine(GameState state) => State = state;

    public HeroStats Stats
    {
        get
        {
            var gear = State.Profile.Equipped.Values.Select(GameCatalog.Item).ToArray();
            var rewards = State.Run?.Rewards ?? [];
            int Count(RewardKind kind) => rewards.Count(x => x == kind);
            return new((18 + State.Profile.Training * 2 + gear.Sum(x => x.Attack)) * (1 + .25 * Count(RewardKind.Power)),
                (240 + State.Profile.Training * 12 + gear.Sum(x => x.Health)) * (1 + .25 * Count(RewardKind.Vitality)),
                .75 * Math.Pow(.82, Count(RewardKind.Haste)), 5 * Math.Pow(.78, Count(RewardKind.Skill)),
                Math.Min(.8, .1 + .18 * Count(RewardKind.Critical)),
                gear.Count(x => x.Set == GearSet.Storm) / 3, gear.Count(x => x.Set == GearSet.Ember) / 3,
                gear.Where(x => x.Epic).Select(x => x.Effect).ToHashSet());
        }
    }

    public bool Start(DungeonKind kind, int tier, GearSet targetSet = GearSet.Storm)
    {
        if (!CanManage || !Enum.IsDefined(kind) || tier < 1 || tier > State.Profile.UnlockedTier ||
            targetSet is not (GearSet.Storm or GearSet.Ember) || (kind == DungeonKind.Abyss && State.Profile.Tickets < 1)) return false;
        if (kind == DungeonKind.Abyss) State.Profile.Tickets--;
        State.Run = new DungeonRun { Kind = kind, Tier = tier, TargetSet = targetSet };
        State.Run.Health = Stats.MaxHealth;
        Paused = false;
        SpawnWave();
        Log($"进入 {GameCatalog.DungeonName(kind)} · 难度 {tier}" + (kind == DungeonKind.Abyss ? "，消耗门票 1 张。" : "。"));
        return true;
    }

    public bool Equip(string id)
    {
        if (!CanManage || !State.Profile.Inventory.Contains(id)) return false;
        var item = GameCatalog.Item(id);
        State.Profile.Equipped[item.Slot] = id;
        Revision++;
        return true;
    }

    public bool Unequip(GearSlot slot)
    {
        if (!CanManage || !State.Profile.Equipped.Remove(slot)) return false;
        Revision++;
        return true;
    }

    public bool Salvage(string id)
    {
        if (!CanManage || State.Profile.Equipped.ContainsValue(id) || !State.Profile.Inventory.Remove(id)) return false;
        ConvertDuplicate(GameCatalog.Item(id));
        Log("分解 " + GameCatalog.Item(id).Name);
        return true;
    }

    public void GrantItem(string id)
    {
        var item = GameCatalog.Item(id);
        if (State.Profile.Inventory.Contains(id))
        { ConvertDuplicate(item); Log($"重复装备 {item.Name} 自动转为金币" + (item.Epic ? "和深渊碎片。" : "。")); }
        else { State.Profile.Inventory.Add(id); Log("获得 " + (item.Epic ? "史诗·" : "") + item.Name); }
    }

    private void ConvertDuplicate(GearDefinition item)
    {
        State.Profile.Gold = Math.Min(1_000_000, State.Profile.Gold + (item.Epic ? 60 : item.Set != GearSet.None ? 25 : 10));
        if (item.Epic) State.Profile.Fragments = Math.Min(10000, State.Profile.Fragments + 1);
    }

    public bool ExchangeTicket()
    {
        if (!CanManage || State.Profile.Fragments < 5 || State.Profile.Tickets >= 10000) return false;
        State.Profile.Fragments -= 5;
        State.Profile.Tickets++;
        Log("用 5 枚碎片兑换了 1 张深渊门票。");
        return true;
    }

    public int TrainingCost => (State.Profile.Training + 1) * 75;
    public bool Train()
    {
        if (!CanManage || State.Profile.Training >= 30 || State.Profile.Gold < TrainingCost) return false;
        State.Profile.Gold -= TrainingCost;
        State.Profile.Training++;
        Log("完成修行：永久攻击 +2，生命 +12。");
        return true;
    }

    public void Retreat()
    {
        if (CanManage) return;
        State.Run!.Phase = RunPhase.Defeat;
        State.Run.Choices.Clear();
        State.Run.Effects.Clear();
        Log("已撤离；获得的战利品保留，深渊门票不退还。");
    }

    public bool ChooseReward(RewardKind choice)
    {
        var run = State.Run;
        if (run?.Phase != RunPhase.Reward || !run.Choices.Contains(choice)) return false;
        double oldMax = Stats.MaxHealth;
        run.Rewards.Add(choice);
        run.Choices.Clear();
        if (choice == RewardKind.Vitality) run.Health += Stats.MaxHealth - oldMax;
        if (choice == RewardKind.Recovery) run.Health = Math.Min(Stats.MaxHealth, run.Health + Stats.MaxHealth * .45);
        run.Wave++;
        run.Phase = RunPhase.Fighting;
        SpawnWave();
        Log("获得祝福：" + GameCatalog.Reward(choice).Name);
        return true;
    }

    public void Tick(double seconds)
    {
        if (Paused || State.Run?.Phase != RunPhase.Fighting || !double.IsFinite(seconds) || seconds <= 0) return;
        // Never catch up minutes of hidden-window time or process unbounded caller input.
        double remaining = Math.Min(seconds, .25);
        while (remaining > .00001 && State.Run.Phase == RunPhase.Fighting)
        {
            double step = Math.Min(.05, remaining);
            Step(step);
            remaining -= step;
        }
    }

    private void SpawnWave()
    {
        var run = State.Run!;
        run.Enemies.Clear();
        run.Effects.Clear();
        bool boss = run.Wave == GameCatalog.WaveCount(run.Kind);
        int count = boss ? (run.Kind == DungeonKind.Abyss ? 3 : 2) : 3 + (run.Wave % 2);
        double scale = 1 + (run.Tier - 1) * .32;
        if (run.Kind == DungeonKind.Otherworld) scale *= 1.12;
        if (run.Kind == DungeonKind.Abyss) scale *= 1.35;
        for (int i = 0; i < count; i++)
        {
            var rank = boss && i == 0 ? EnemyRank.Boss : i == 0 && run.Wave % 2 == 0 ? EnemyRank.Elite : EnemyRank.Normal;
            string id = rank == EnemyRank.Boss ? (run.Kind == DungeonKind.Abyss ? new[] { "abyss-flame", "abyss-frost", "abyss-void" }[Next(3)] : "warden")
                : new[] { "slime", "skeleton", "wisp" }[Next(3)];
            var definition = GameCatalog.Enemy(id);
            double health = definition.Health * scale * (rank == EnemyRank.Elite ? 2.2 : 1);
            run.Enemies.Add(new EnemyState { Id = ++run.NextEnemyId, DefinitionId = id, Rank = rank,
                X = 390 + Next(210), Y = 65 + Next(230), MaxHealth = health, Health = health,
                Damage = definition.Damage * scale * (rank == EnemyRank.Elite ? 1.4 : 1),
                Speed = definition.Speed, Cooldown = .6 + Roll(), SpecialCooldown = 3 + Roll() * 2 });
        }
    }

    private void FinishWave()
    {
        var run = State.Run!;
        run.Effects.Clear();
        if (run.Wave == GameCatalog.WaveCount(run.Kind))
        {
            run.Phase = RunPhase.Victory;
            State.Profile.Clears = Math.Min(1_000_000, State.Profile.Clears + 1);
            if (run.Kind != DungeonKind.Abyss) State.Profile.Fragments = Math.Min(10000, State.Profile.Fragments + 1);
            State.Profile.UnlockedTier = Math.Min(20, Math.Max(State.Profile.UnlockedTier, run.Tier + 1));
            Log("通关！战利品已收好。" + (run.Kind != DungeonKind.Abyss ? "获得深渊碎片 1 枚。" : "深渊史诗已收入背包。"));
        }
        else if (run.Wave % 2 == 0)
        {
            run.Phase = RunPhase.Reward;
            var pool = Enum.GetValues<RewardKind>().ToList();
            for (int i = 0; i < 3; i++) { int index = Next(pool.Count); run.Choices.Add(pool[index]); pool.RemoveAt(index); }
            Log("发现祝福泉：选择一项本局奖励后继续。");
        }
        else { run.Wave++; SpawnWave(); Revision++; }
        // Breathing room between waves makes early farming viable without a healer build.
        run.Health = Math.Min(Stats.MaxHealth, run.Health + Stats.MaxHealth * .12);
    }

    private void Loot(EnemyState enemy)
    {
        var run = State.Run!;
        State.Profile.Kills = Math.Min(1_000_000, State.Profile.Kills + 1);
        State.Profile.Gold = Math.Min(1_000_000, State.Profile.Gold + (enemy.Rank == EnemyRank.Boss ? 35 : enemy.Rank == EnemyRank.Elite ? 10 : 3));
        if (GameCatalog.DropsTicket(run.Kind, enemy.Rank, Roll()))
        { State.Profile.Tickets = Math.Min(10000, State.Profile.Tickets + 1); Log("稀有掉落：深渊门票 ×1！"); }
        if (run.Kind == DungeonKind.Abyss && enemy.Rank == EnemyRank.Boss)
            GrantItem(GameCatalog.Items.Where(x => x.Epic).ElementAt(Next(9)).Id);
        else if (run.Kind == DungeonKind.Otherworld && enemy.Rank != EnemyRank.Normal)
            GrantItem(GameCatalog.Items.Where(x => x.Set == run.TargetSet).ElementAt(Next(9)).Id);
        else if (enemy.Rank == EnemyRank.Boss || Roll() < (enemy.Rank == EnemyRank.Elite ? .6 : .18))
            GrantItem(GameCatalog.Items.Where(x => x.Set == GearSet.None && !x.Epic).ElementAt(Next(9)).Id);
        Revision++;
    }

    private double Roll()
    {
        uint x = State.RandomState;
        x ^= x << 13; x ^= x >> 17; x ^= x << 5;
        State.RandomState = x;
        return x / ((double)uint.MaxValue + 1);
    }
    private int Next(int count) => (int)(Roll() * count);
    private void Log(string message)
    {
        State.Journal.Insert(0, message);
        if (State.Journal.Count > 40) State.Journal.RemoveAt(40);
        Revision++;
    }
}
