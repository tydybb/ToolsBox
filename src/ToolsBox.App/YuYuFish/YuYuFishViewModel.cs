using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using ToolsBox.App.Infrastructure;
using ToolsBox.Core.YuYuFish;

namespace ToolsBox.App.YuYuFish;

public sealed class YuYuFishViewModel : ObservableObject, IDisposable
{
    private readonly IGameSaveStore? _store;
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = new();
    private readonly bool _useTimer;
    private readonly bool _loaded;
    private bool _disposed;
    private long _savedRevision = -1;
    private double _sinceSave;
    private double _sinceRefresh;
    private double _accumulator;
    private int _selectedTier = 1;
    private GearSet _targetSet = GearSet.Storm;
    private bool _autoContinue;
    private string _saveStatus = "尚未保存";
    private bool _saveBlocked;
    private IReadOnlyList<GearRow> _inventory = [];
    private IReadOnlyList<EquipmentRow> _equipment = [];
    private IReadOnlyList<RewardRow> _rewards = [];

    public GameEngine Game { get; private set; } = new();
    public event EventHandler? FrameChanged;
    public RelayCommand StartNormalCommand { get; }
    public RelayCommand StartOtherworldCommand { get; }
    public RelayCommand StartAbyssCommand { get; }
    public RelayCommand PauseCommand { get; }
    public RelayCommand RetreatCommand { get; }
    public RelayCommand ExchangeCommand { get; }
    public RelayCommand TrainCommand { get; }
    public RelayCommand SaveCommand { get; }

    public YuYuFishViewModel() : this(null, true) { }
    public YuYuFishViewModel(IGameSaveStore? store, bool useTimer = true)
    {
        _useTimer = useTimer;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += OnTick;
        try
        {
            _store = store ?? new GameSaveStore();
            var state = _store.Load();
            Game = state is null ? new GameEngine() : new GameEngine(state) { Paused = true };
            _loaded = true;
            _saveStatus = _store.RecoveryMessage.Length > 0 ? _store.RecoveryMessage : state is null
                ? "新旅程 · 战利品与进度自动保存" : "已载入存档 · 点击继续探险";
        }
        catch (Exception error) when (IsStorageError(error))
        { _saveBlocked = true; _saveStatus = "读取失败，游戏已锁定且原存档保留：" + error.Message; }

        StartNormalCommand = new RelayCommand(() => Start(DungeonKind.Normal), () => CanManage);
        StartOtherworldCommand = new RelayCommand(() => Start(DungeonKind.Otherworld), () => CanManage);
        StartAbyssCommand = new RelayCommand(() => Start(DungeonKind.Abyss), () => CanManage && Game.State.Profile.Tickets > 0);
        PauseCommand = new RelayCommand(() => { if (!CanPlay) return; Game.Paused = !Game.Paused; _clock.Restart(); Refresh(); }, () => CanPlay && !Game.CanManage);
        RetreatCommand = new RelayCommand(() => Mutate(() => { Game.Retreat(); return true; }), () => CanPlay && !Game.CanManage);
        ExchangeCommand = new RelayCommand(() => Mutate(Game.ExchangeTicket), () => CanManage && Game.State.Profile.Fragments >= 5);
        TrainCommand = new RelayCommand(() => Mutate(Game.Train), () => CanManage && Game.State.Profile.Training < 30 && Game.State.Profile.Gold >= Game.TrainingCost);
        SaveCommand = new RelayCommand(() => { Save(); Refresh(true); }, () => _loaded && !_disposed);
        Refresh(true);
    }

    private static bool IsStorageError(Exception e) => e is IOException or InvalidDataException or UnauthorizedAccessException or
        System.Text.Json.JsonException or NotSupportedException or InvalidOperationException or System.Security.SecurityException;
    private bool CanPlay => _loaded && !_disposed && !SaveBlocked;
    public bool CanManage => CanPlay && Game.CanManage;
    public bool SaveBlocked { get => _saveBlocked; private set => SetProperty(ref _saveBlocked, value); }
    public string SaveStatus { get => _saveStatus; private set => SetProperty(ref _saveStatus, value); }
    public string SavePath => _store?.FilePath ?? GameSaveStore.DefaultPath;
    public int SelectedTier { get => _selectedTier; set => SetProperty(ref _selectedTier, Math.Clamp(value, 1, Game.State.Profile.UnlockedTier)); }
    public IReadOnlyList<int> Tiers => Enumerable.Range(1, Game.State.Profile.UnlockedTier).ToArray();
    public GearSet TargetSet { get => _targetSet; set => SetProperty(ref _targetSet, value); }
    public IReadOnlyList<SetChoice> SetChoices { get; } = [new(GearSet.Storm, "终焉雷暴"), new(GearSet.Ember, "余烬行者")];
    public bool AutoContinue { get => _autoContinue; set => SetProperty(ref _autoContinue, value); }
    public string Wallet => $"金币 {Game.State.Profile.Gold}   /   门票 {Game.State.Profile.Tickets}   /   碎片 {Game.State.Profile.Fragments}";
    public string Career => $"击败 {Game.State.Profile.Kills}  ·  通关 {Game.State.Profile.Clears}  ·  修行 {Game.State.Profile.Training}/30";
    public string TrainingLabel => Game.State.Profile.Training >= 30 ? "修行已满" : $"修行 · {Game.TrainingCost} 金币";
    public string PauseLabel => SaveBlocked ? "保存受阻" : Game.Paused ? "继续探险" : "暂停";
    public string PauseHint => SaveBlocked ? "保存失败，为保护进度暂时不能继续。请查看下方原因，修复后点击“保存 / 重试”，再继续探险。" : "暂停或继续当前探险";
    public string Status => Game.State.Run is not { } run ? "营地 · 选择副本，开始旅程" :
        $"{GameCatalog.DungeonName(run.Kind)}  ·  难度 {run.Tier}  ·  第 {run.Wave}/{GameCatalog.WaveCount(run.Kind)} 波  ·  " +
        (SaveBlocked ? "保存失败 · 请点击“保存 / 重试”" : run.Phase switch { RunPhase.Reward => "选择祝福", RunPhase.Victory => "通关 / 可换装", RunPhase.Defeat => "返回营地 / 可换装", _ => Game.Paused ? "已暂停" : "自动战斗" });
    public double MaxHealth => Game.Stats.MaxHealth;
    public double Health => Game.State.Run?.Health ?? MaxHealth;
    public string HealthText => $"生命 {Health:0}/{MaxHealth:0}";
    public string StatsText => $"攻击 {Game.Stats.Attack:0}  ·  暴击 {Game.Stats.CriticalChance:P0}  ·  技能 {Game.Stats.SkillInterval:0.0}s";
    public string BuildText => $"终焉雷暴 {SetCount(GearSet.Storm)}/9    余烬行者 {SetCount(GearSet.Ember)}/9\n" +
        (Game.Stats.StormStage == 0 && Game.Stats.EmberStage == 0 ? "当前形态：近身旋风" :
            string.Join(" + ", new[] { StormShape(), EmberShape() }.Where(x => x.Length > 0)));
    public string BuffText => Game.State.Run?.Rewards.Count > 0 ? "本局祝福：" +
        string.Join(" · ", Game.State.Run.Rewards.Select(x => GameCatalog.Reward(x).Name)) : "本局祝福：尚未获得";
    public string Journal => string.Join(Environment.NewLine, Game.State.Journal.Take(12));
    public IReadOnlyList<GearRow> Inventory { get => _inventory; private set => SetProperty(ref _inventory, value); }
    public IReadOnlyList<EquipmentRow> Equipment { get => _equipment; private set => SetProperty(ref _equipment, value); }
    public IReadOnlyList<RewardRow> Rewards { get => _rewards; private set => SetProperty(ref _rewards, value); }
    private int SetCount(GearSet set) => Game.State.Profile.Equipped.Values.Count(id => GameCatalog.Item(id).Set == set);
    private string StormShape() => Game.Stats.StormStage switch { 1 => "飞行龙卷", 2 => "三重龙卷", 3 => "雷暴连锁", _ => "" };
    private string EmberShape() => Game.Stats.EmberStage switch { 1 => "余烬火池", 2 => "三段火径", 3 => "炼狱爆燃", _ => "" };

    private void Start(DungeonKind kind) => Mutate(() => Game.Start(kind, SelectedTier, TargetSet));
    private void Mutate(Func<bool> operation)
    {
        if (!CanPlay || !operation()) return;
        // Ticket deduction is flushed before the next simulation step can execute.
        Save();
        Refresh(true);
        FrameChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetActive(bool active)
    {
        if (_disposed) return;
        if (active)
        { _clock.Restart(); if (_useTimer && _loaded) _timer.Start(); }
        else
        {
            _timer.Stop(); _clock.Reset(); _accumulator = 0;
            Game.Paused = true;
            if (_loaded) Save();
            Refresh(true);
        }
    }

    private void OnTick(object? sender, EventArgs e)
    {
        double elapsed = _clock.Elapsed.TotalSeconds;
        _clock.Restart();
        Advance(elapsed);
    }

    public void Advance(double seconds)
    {
        if (!CanPlay || !double.IsFinite(seconds) || seconds <= 0) return;
        double elapsed = Math.Min(seconds, .25);
        _accumulator += elapsed;
        long before = Game.Revision;
        while (_accumulator >= .05)
        {
            Game.Tick(.05);
            _accumulator -= .05;
        }
        if (AutoContinue && !Game.Paused && Game.State.Run is { Phase: RunPhase.Reward } run)
            Game.ChooseReward(run.Choices[0]);
        // Automatic farming repeats only ordinary runs; abyss always requires a deliberate entry.
        if (AutoContinue && !Game.Paused && Game.State.Run is { Phase: RunPhase.Victory, Kind: DungeonKind.Normal } completed)
            Game.Start(DungeonKind.Normal, completed.Tier);
        _sinceSave += elapsed;
        _sinceRefresh += elapsed;
        bool changed = before != Game.Revision;
        if (Game.Revision != _savedRevision || (_sinceSave >= 5 && !Game.Paused && !Game.CanManage)) Save();
        if (changed || _sinceRefresh >= .2) { Refresh(changed); _sinceRefresh = 0; }
        FrameChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Save()
    {
        if (!_loaded || _disposed) return;
        try
        {
            _store!.Save(Game.State);
            _savedRevision = Game.Revision;
            _sinceSave = 0;
            SaveBlocked = false;
            SaveStatus = $"已保存 {DateTime.Now:HH:mm:ss} · 可安全退出";
        }
        catch (Exception error) when (IsStorageError(error))
        {
            Game.Paused = true;
            SaveBlocked = true;
            SaveStatus = "保存失败，已暂停并保留当前进度；修复后点“保存 / 重试”：" + error.Message;
        }
    }

    private void Refresh(bool collections = false)
    {
        if (collections)
        {
            Inventory = Game.State.Profile.Inventory.Select(GameCatalog.Item).OrderByDescending(x => x.Epic).ThenBy(x => x.Set).ThenBy(x => x.Slot)
                .Select(item => new GearRow(item, Game.State.Profile.Equipped.ContainsValue(item.Id),
                    new RelayCommand(() => Mutate(() => Game.Equip(item.Id)), () => CanManage),
                    new RelayCommand(() => Mutate(() => Game.Salvage(item.Id)), () => CanManage && !Game.State.Profile.Equipped.ContainsValue(item.Id)))).ToArray();
            Equipment = Enum.GetValues<GearSlot>().Select(slot => new EquipmentRow(GameCatalog.SlotName(slot),
                Game.State.Profile.Equipped.TryGetValue(slot, out var id) ? GameCatalog.Item(id).Name : "空槽",
                new RelayCommand(() => Mutate(() => Game.Unequip(slot)), () => CanManage && Game.State.Profile.Equipped.ContainsKey(slot))) { SlotKind = slot }).ToArray();
            Rewards = (Game.State.Run?.Choices ?? []).Select(kind => new RewardRow(GameCatalog.Reward(kind),
                new RelayCommand(() => Mutate(() => Game.ChooseReward(kind)), () => CanPlay))).ToArray();
        }
        foreach (string name in new[] { nameof(Wallet), nameof(Career), nameof(TrainingLabel), nameof(PauseLabel), nameof(PauseHint), nameof(Status),
                     nameof(Health), nameof(MaxHealth), nameof(HealthText), nameof(StatsText), nameof(BuildText), nameof(BuffText), nameof(Journal), nameof(Tiers), nameof(CanManage) })
            OnPropertyChanged(name);
        foreach (var command in new[] { StartNormalCommand, StartOtherworldCommand, StartAbyssCommand, PauseCommand, RetreatCommand, ExchangeCommand, TrainCommand, SaveCommand })
            command.RaiseCanExecuteChanged();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _timer.Stop(); _timer.Tick -= OnTick;
        if (_loaded) Save();
        _disposed = true;
        _store?.Dispose();
    }
}

public sealed record SetChoice(GearSet Value, string Name);
public sealed record EquipmentRow(string Slot, string Name, RelayCommand UnequipCommand)
{
    public GearSlot SlotKind { get; init; }
    public System.Windows.Media.ImageSource? Icon => DarkFantasyArt.ForSlot(SlotKind);
    public double IconOpacity => Name == "空槽" ? .28 : 1;
}
public sealed record RewardRow(RewardDefinition Reward, RelayCommand ChooseCommand);
public sealed record GearRow(GearDefinition Item, bool Equipped, RelayCommand EquipCommand, RelayCommand SalvageCommand)
{
    public System.Windows.Media.ImageSource? Icon => DarkFantasyArt.ForSlot(Item.Slot);
    public string Label => (Equipped ? "[已装备] " : "") + Item.Name;
    public string Summary => $"{GameCatalog.SlotName(Item.Slot)} · {(Item.Epic ? "史诗" : Item.Set == GearSet.None ? "普通" : "异界")} · 攻击 +{Item.Attack} / 生命 +{Item.Health}";
    public string Color => Item.Epic ? "#B87A12" : Item.Set != GearSet.None ? "#9172CE" : "#71869C";
}
