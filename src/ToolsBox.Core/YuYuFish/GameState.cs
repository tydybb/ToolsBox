using System.Text.Json.Serialization;

namespace ToolsBox.Core.YuYuFish;

public enum GearSlot { Weapon, Head, Shoulder, Chest, Belt, Legs, Boots, Necklace, Ring }
public enum GearSet { None, Storm, Ember }
public enum EpicEffect { None, Solar, Echo, Lightning, Barrier, Siphon, Cinder, Afterimage, Rewind, Resonance }
public enum DungeonKind { Normal, Otherworld, Abyss }
public enum EnemyRank { Normal, Elite, Boss }
public enum RunPhase { Fighting, Reward, Victory, Defeat }
public enum SkillShape { Whirlwind, Tornado, TripleTornado, Thunderstorm, FireField, FireTrail, Inferno, Burst, Lightning, Echo }
public enum RewardKind { Power, Vitality, Haste, Recovery, Critical, Skill }

public sealed class GameState
{
    [JsonRequired]
    public int Version { get; set; } = 1;
    [JsonRequired]
    public uint RandomState { get; set; } = 1;
    [JsonRequired]
    public PlayerProfile Profile { get; set; } = new();
    [JsonRequired]
    public DungeonRun? Run { get; set; }
    [JsonRequired]
    public List<string> Journal { get; set; } = [];
}

public sealed class PlayerProfile
{
    [JsonRequired]
    public int Gold { get; set; }
    [JsonRequired]
    public int Tickets { get; set; }
    [JsonRequired]
    public int Fragments { get; set; }
    [JsonRequired]
    public int Training { get; set; }
    [JsonRequired]
    public int UnlockedTier { get; set; } = 1;
    [JsonRequired]
    public int Kills { get; set; }
    [JsonRequired]
    public int Clears { get; set; }
    // Collection inventory: one copy of each definition. Duplicates convert to gold/fragments.
    [JsonRequired]
    public List<string> Inventory { get; set; } = ["common-Weapon"];
    [JsonRequired]
    public Dictionary<GearSlot, string> Equipped { get; set; } = new() { [GearSlot.Weapon] = "common-Weapon" };
}

public sealed class DungeonRun
{
    [JsonRequired]
    public DungeonKind Kind { get; set; }
    [JsonRequired]
    public GearSet TargetSet { get; set; } = GearSet.Storm;
    [JsonRequired]
    public int Tier { get; set; } = 1;
    [JsonRequired]
    public int Wave { get; set; } = 1;
    [JsonRequired]
    public RunPhase Phase { get; set; } = RunPhase.Fighting;
    [JsonRequired]
    public double HeroX { get; set; } = 130;
    [JsonRequired]
    public double HeroY { get; set; } = 180;
    [JsonRequired]
    public double Health { get; set; }
    [JsonRequired]
    public double Elapsed { get; set; }
    [JsonRequired]
    public double AttackCooldown { get; set; }
    [JsonRequired]
    public double SkillCooldown { get; set; }
    [JsonRequired]
    public double ProcCooldown { get; set; }
    [JsonRequired]
    public double Travel { get; set; }
    [JsonRequired]
    public int Attacks { get; set; }
    [JsonRequired]
    public int Casts { get; set; }
    [JsonRequired]
    public int NextEnemyId { get; set; }
    [JsonRequired]
    public List<EnemyState> Enemies { get; set; } = [];
    [JsonRequired]
    public List<SkillEffect> Effects { get; set; } = [];
    [JsonRequired]
    public List<RewardKind> Choices { get; set; } = [];
    [JsonRequired]
    public List<RewardKind> Rewards { get; set; } = [];
}

public sealed class EnemyState
{
    [JsonRequired]
    public int Id { get; set; }
    [JsonRequired]
    public string DefinitionId { get; set; } = "slime";
    [JsonRequired]
    public EnemyRank Rank { get; set; }
    [JsonRequired]
    public double X { get; set; }
    [JsonRequired]
    public double Y { get; set; }
    [JsonRequired]
    public double Health { get; set; }
    [JsonRequired]
    public double MaxHealth { get; set; }
    [JsonRequired]
    public double Damage { get; set; }
    [JsonRequired]
    public double Speed { get; set; }
    [JsonRequired]
    public double Cooldown { get; set; }
    [JsonRequired]
    public double SpecialCooldown { get; set; } = 5;
    [JsonRequired]
    public double Telegraph { get; set; }
    [JsonRequired]
    public double TargetX { get; set; }
    [JsonRequired]
    public double TargetY { get; set; }
}

public sealed class SkillEffect
{
    [JsonRequired]
    public SkillShape Shape { get; set; }
    [JsonRequired]
    public double X { get; set; }
    [JsonRequired]
    public double Y { get; set; }
    [JsonRequired]
    public double Vx { get; set; }
    [JsonRequired]
    public double Vy { get; set; }
    [JsonRequired]
    public double Radius { get; set; }
    [JsonRequired]
    public double Damage { get; set; }
    [JsonRequired]
    public double Remaining { get; set; }
    [JsonRequired]
    public double Pulse { get; set; }
    [JsonRequired]
    public double Delay { get; set; }
    [JsonRequired]
    public bool Chains { get; set; }
}

public sealed record GearDefinition(string Id, string Name, GearSlot Slot, GearSet Set, bool Epic,
    int Attack, int Health, EpicEffect Effect, string Description);
public sealed record EnemyDefinition(string Id, string Name, double Health, double Damage, double Speed, string Color);
public sealed record RewardDefinition(RewardKind Kind, string Name, string Description);
public sealed record HeroStats(double Attack, double MaxHealth, double AttackInterval, double SkillInterval,
    double CriticalChance, int StormStage, int EmberStage, HashSet<EpicEffect> Epics);
