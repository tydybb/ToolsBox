namespace ToolsBox.Core.YuYuFish;

public static class GameCatalog
{
    public static IReadOnlyList<GearDefinition> Items { get; } = BuildItems();
    public static IReadOnlyList<EnemyDefinition> Enemies { get; } = new EnemyDefinition[]
    {
        new("slime", "苔藓团", 32, 4, 24, "#6CBE92"),
        new("skeleton", "遗迹守卫", 45, 5, 29, "#D8CFB5"),
        new("wisp", "游火", 27, 6, 39, "#C494E8"),
        new("warden", "石门守望者", 220, 9, 20, "#B88D69"),
        new("abyss-flame", "焚潮魔像", 420, 13, 22, "#E29165"),
        new("abyss-frost", "霜墓领主", 390, 12, 27, "#87CDE1"),
        new("abyss-void", "虚空织者", 360, 11, 32, "#BC91EB")
    };
    public static IReadOnlyList<RewardDefinition> Rewards { get; } = new RewardDefinition[]
    {
        new(RewardKind.Power, "磨亮刀锋", "本局攻击 +25%"),
        new(RewardKind.Vitality, "潮汐护佑", "本局生命上限 +25%，并恢复对应生命"),
        new(RewardKind.Haste, "轻盈步伐", "本局普通攻击间隔缩短 18%"),
        new(RewardKind.Recovery, "泉水回响", "立即恢复 45% 生命；本局击杀额外回复 3 点生命"),
        new(RewardKind.Critical, "洞察弱点", "本局暴击率 +18%（上限 80%）"),
        new(RewardKind.Skill, "灵感涌流", "本局技能冷却缩短 22%")
    };
    public static GearDefinition Item(string id) => Items.First(x => x.Id == id);
    public static EnemyDefinition Enemy(string id) => Enemies.First(x => x.Id == id);
    public static RewardDefinition Reward(RewardKind kind) => Rewards.First(x => x.Kind == kind);
    public static string SlotName(GearSlot slot) => new[] { "武器", "头部", "肩部", "上衣", "腰带", "下装", "鞋子", "项链", "戒指" }[(int)slot];
    public static string SetName(GearSet set) => set switch { GearSet.Storm => "终焉雷暴", GearSet.Ember => "余烬行者", _ => "无套装" };
    public static string DungeonName(DungeonKind kind) => kind switch { DungeonKind.Normal => "苔石遗迹", DungeonKind.Otherworld => "异界裂隙", _ => "深渊回廊" };
    public static int WaveCount(DungeonKind kind) => kind == DungeonKind.Abyss ? 4 : 6;
    public static string SetDescription(GearSet set) => set == GearSet.Storm
        ? "3 件：旋风变为向前移动的龙卷；6 件：发射三道龙卷；9 件：龙卷命中引发连锁雷击。"
        : "3 件：旋风留下燃烧区域；6 件：额外沿目标方向铺设三段火径；9 件：扩展为炼狱并让燃烧击杀引发爆炸。";
    public static bool DropsTicket(DungeonKind kind, EnemyRank rank, double roll) => kind != DungeonKind.Abyss &&
        roll < (rank == EnemyRank.Boss ? (kind == DungeonKind.Otherworld ? .05 : .02) : rank == EnemyRank.Elite ? .003 : 0);

    private static IReadOnlyList<GearDefinition> BuildItems()
    {
        var result = new List<GearDefinition>();
        foreach (var slot in Enum.GetValues<GearSlot>())
        {
            result.Add(new($"common-{slot}", "旅人·" + SlotName(slot), slot, GearSet.None, false,
                slot == GearSlot.Weapon ? 5 : 2, slot == GearSlot.Weapon ? 0 : 12, EpicEffect.None, "可靠的旅途装备。"));
            foreach (var set in new[] { GearSet.Storm, GearSet.Ember })
                result.Add(new($"{set}-{slot}", SetName(set) + "·" + SlotName(slot), slot, set, false,
                    slot == GearSlot.Weapon ? 10 : 4, 18, EpicEffect.None, SetDescription(set)));
        }
        string[] names = ["吞日之刃", "虚空观测者", "奔雷肩甲", "静海壁垒", "噬生束带", "余火长裤", "时隙旅者", "回溯吊坠", "因果逆转之戒"];
        string[] descriptions = ["每第 6 次普攻触发烈焰爆炸。", "每第 4 次技能生成延迟 0.7 秒的镜像。",
            "普攻额外雷击最近的另一目标，冷却 2 秒。", "受到的所有伤害降低 25%。", "每次击杀恢复 6 点生命。",
            "每次技能在目标位置留下持续 3 秒的燃烧区域。", "每移动 100 距离生成攻击残影。", "每次击杀减少技能剩余冷却 0.8 秒。", "暴击时触发一次周围共鸣，伤害为攻击的 60%。"];
        foreach (var slot in Enum.GetValues<GearSlot>())
            result.Add(new($"epic-{slot}", names[(int)slot], slot, GearSet.None, true,
                slot == GearSlot.Weapon ? 20 : 7, 30, (EpicEffect)((int)slot + 1), descriptions[(int)slot]));
        return result.AsReadOnly();
    }
}
