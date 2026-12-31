using ToolsBox.Core.YuYuFish;

namespace ToolsBox.App.YuYuFish;

public sealed class ActorMotion
{
    public double X { get; internal set; }
    public double Y { get; internal set; }
    public double Health { get; internal set; }
    public double Cooldown { get; internal set; }
    public bool Moving { get; internal set; }
    public bool FacingLeft { get; internal set; }
    public double HitUntil { get; internal set; }
    public double AttackUntil { get; internal set; }
    public string DefinitionId { get; internal set; } = "";
}

/// <summary>Transient animation state only. Uses simulation time, so pause freezes every combat effect.</summary>
public sealed class CombatPresentation
{
    private DungeonRun? _run;
    private double _lastTime = -1;
    private int _attacks;
    private int _casts;
    private readonly Dictionary<int, ActorMotion> _enemies = new();
    public ActorMotion Hero { get; private set; } = new();
    public double CastUntil { get; private set; }
    public IReadOnlyDictionary<int, ActorMotion> Enemies => _enemies;

    public void Update(DungeonRun? run)
    {
        if (!ReferenceEquals(run, _run) || (run is not null && run.Elapsed < _lastTime))
        {
            _run = run; _lastTime = -1; _enemies.Clear(); CastUntil = 0;
            Hero = new() { X = run?.HeroX ?? 0, Y = run?.HeroY ?? 0, Health = run?.Health ?? 0 };
            _attacks = run?.Attacks ?? 0; _casts = run?.Casts ?? 0;
        }
        if (run is null || run.Elapsed == _lastTime) return;
        double now = run.Elapsed;
        UpdateActor(Hero, run.HeroX, run.HeroY, run.Health, now);
        if (run.Attacks > _attacks) Hero.AttackUntil = now + .24;
        if (run.Casts > _casts) CastUntil = now + .48;
        var nearest = run.Enemies.MinBy(e => Math.Pow(e.X - run.HeroX, 2) + Math.Pow(e.Y - run.HeroY, 2));
        if (!Hero.Moving && nearest is not null && Math.Abs(nearest.X - Hero.X) > 2) Hero.FacingLeft = nearest.X < Hero.X;
        _attacks = run.Attacks; _casts = run.Casts;
        foreach (var enemy in run.Enemies)
        {
            if (!_enemies.TryGetValue(enemy.Id, out var motion))
                _enemies[enemy.Id] = motion = new() { X = enemy.X, Y = enemy.Y, Health = enemy.Health, Cooldown = enemy.Cooldown, DefinitionId = enemy.DefinitionId };
            UpdateActor(motion, enemy.X, enemy.Y, enemy.Health, now);
            if (enemy.Cooldown > motion.Cooldown + .2) motion.AttackUntil = now + .2;
            motion.Cooldown = enemy.Cooldown;
            if (Math.Abs(run.HeroX - enemy.X) > 2) motion.FacingLeft = run.HeroX < enemy.X;
        }
        var live = run.Enemies.Select(e => e.Id).ToHashSet();
        foreach (int id in _enemies.Keys.Where(id => !live.Contains(id)).ToArray()) _enemies.Remove(id);
        _lastTime = now;
    }

    private static void UpdateActor(ActorMotion motion, double x, double y, double health, double time)
    {
        motion.Moving = Math.Abs(x - motion.X) + Math.Abs(y - motion.Y) > .05;
        if (Math.Abs(x - motion.X) > .05) motion.FacingLeft = x < motion.X;
        if (health < motion.Health) motion.HitUntil = time + .16;
        motion.X = x; motion.Y = y; motion.Health = health;
    }
}
