namespace ToolsBox.Core.YuYuFish;

public sealed partial class GameEngine
{
    private void Step(double dt)
    {
        var run = State.Run!;
        var stats = Stats;
        run.Elapsed += dt;
        run.AttackCooldown -= dt;
        run.SkillCooldown -= dt;
        run.ProcCooldown -= dt;
        var target = run.Enemies.Where(x => x.Health > 0).MinBy(x => Distance(x.X, x.Y, run.HeroX, run.HeroY));
        if (target is not null)
        {
            double distance = Distance(target.X, target.Y, run.HeroX, run.HeroY);
            if (distance > 30)
            {
                double move = Math.Min(72 * dt, distance - 30);
                run.HeroX += (target.X - run.HeroX) / distance * move;
                run.HeroY += (target.Y - run.HeroY) / distance * move;
                run.Travel += move;
                if (stats.Epics.Contains(EpicEffect.Afterimage) && run.Travel >= 100)
                {
                    run.Travel -= 100;
                    AddEffect(SkillShape.Echo, run.HeroX, run.HeroY, 70, stats.Attack * 1.5, .5, delay: .15);
                }
            }
            if (distance <= 36 && run.AttackCooldown <= 0)
            {
                bool critical = Roll() < stats.CriticalChance;
                target.Health -= stats.Attack * (critical ? 1.8 : 1);
                run.Attacks++;
                run.AttackCooldown = stats.AttackInterval;
                AddEffect(SkillShape.Whirlwind, target.X, target.Y, 19, 0, .18);
                if (stats.Epics.Contains(EpicEffect.Solar) && run.Attacks % 6 == 0)
                    AddEffect(SkillShape.Burst, target.X, target.Y, 100, stats.Attack * 2.5, .3);
                if (stats.Epics.Contains(EpicEffect.Resonance) && critical)
                    AddEffect(SkillShape.Burst, target.X, target.Y, 85, stats.Attack * .6, .3);
                if (stats.Epics.Contains(EpicEffect.Lightning) && run.ProcCooldown <= 0)
                {
                    var other = run.Enemies.Where(x => x.Id != target.Id && x.Health > 0).MinBy(x => Distance(x.X, x.Y, target.X, target.Y));
                    if (other is not null)
                    {
                        AddEffect(SkillShape.Lightning, other.X, other.Y, 25, stats.Attack * .9, .3);
                        run.ProcCooldown = 2;
                    }
                }
            }
            if (run.SkillCooldown <= 0 && (stats.StormStage > 0 || stats.EmberStage > 0 || distance <= 100))
            {
                CastSkill(target, stats);
                run.SkillCooldown = stats.SkillInterval;
            }
        }

        foreach (var effect in run.Effects.ToArray())
        {
            if (effect.Delay > 0) { effect.Delay -= dt; continue; }
            effect.Remaining -= dt;
            effect.X += effect.Vx * dt;
            effect.Y += effect.Vy * dt;
            // Visual-only hits have no damage pulse. Decrementing their unused timer
            // made otherwise valid mid-battle saves fail validation after 150 ms.
            if (effect.Damage <= 0) continue;
            effect.Pulse -= dt;
            if (effect.Pulse > 0) continue;
            effect.Pulse = .4;
            var hits = run.Enemies.Where(x => x.Health > 0 && Distance(x.X, x.Y, effect.X, effect.Y) <= effect.Radius).ToArray();
            foreach (var enemy in hits) enemy.Health -= effect.Damage;
            if (effect.Chains && hits.Length > 0)
            {
                foreach (var enemy in run.Enemies.Where(x => x.Health > 0 && !hits.Contains(x))
                             .OrderBy(x => Distance(x.X, x.Y, hits[0].X, hits[0].Y)).Take(2).ToArray())
                    AddEffect(SkillShape.Lightning, enemy.X, enemy.Y, 18, stats.Attack * .7, .25);
            }
        }
        run.Effects.RemoveAll(x => x.Remaining <= 0 || x.X < -100 || x.X > 800 || x.Y < -100 || x.Y > 460);
        ResolveDeaths(stats);

        foreach (var enemy in run.Enemies)
        {
            double distance = Distance(enemy.X, enemy.Y, run.HeroX, run.HeroY);
            enemy.Cooldown -= dt;
            if (distance > 26 && enemy.Telegraph <= 0)
            {
                double move = Math.Min(enemy.Speed * dt, distance - 26);
                enemy.X += (run.HeroX - enemy.X) / distance * move;
                enemy.Y += (run.HeroY - enemy.Y) / distance * move;
            }
            if (distance <= 36 && enemy.Cooldown <= 0)
            {
                Hurt(enemy.Damage, stats);
                enemy.Cooldown = enemy.Rank == EnemyRank.Boss ? 1.5 : 1.8;
            }
            if (enemy.Rank != EnemyRank.Boss) continue;
            enemy.SpecialCooldown -= dt;
            if (enemy.Telegraph > 0)
            {
                enemy.Telegraph -= dt;
                if (enemy.Telegraph <= 0)
                {
                    double radius = enemy.DefinitionId == "abyss-frost" ? 120 : 90;
                    if (Distance(run.HeroX, run.HeroY, enemy.TargetX, enemy.TargetY) < radius)
                        Hurt(enemy.Damage * (enemy.DefinitionId == "abyss-flame" ? 2.4 : 1.6), stats);
                    if (enemy.DefinitionId == "abyss-frost") enemy.Health = Math.Min(enemy.MaxHealth, enemy.Health + enemy.MaxHealth * .04);
                    if (enemy.DefinitionId == "abyss-void")
                    { enemy.X = Math.Clamp(700 - run.HeroX, 50, 650); enemy.Y = Math.Clamp(360 - run.HeroY, 40, 320); }
                    enemy.SpecialCooldown = 5;
                }
            }
            else if (enemy.SpecialCooldown <= 0)
            { enemy.Telegraph = 1; enemy.TargetX = run.HeroX; enemy.TargetY = run.HeroY; }
        }
        if (run.Health <= 0)
        {
            run.Health = 0;
            run.Phase = RunPhase.Defeat;
            run.Effects.Clear();
            Log("本次探险结束。已获得战利品保留；可在营地更换装备、修行或重试。");
        }
        else if (run.Enemies.Count == 0) FinishWave();
    }

    private void CastSkill(EnemyState target, HeroStats stats)
    {
        var run = State.Run!;
        run.Casts++;
        if (stats.StormStage > 0)
        {
            double angle = Math.Atan2(target.Y - run.HeroY, target.X - run.HeroX);
            var shape = stats.StormStage switch { 1 => SkillShape.Tornado, 2 => SkillShape.TripleTornado, _ => SkillShape.Thunderstorm };
            int count = stats.StormStage >= 2 ? 3 : 1;
            for (int i = 0; i < count; i++)
            {
                double a = angle + (count == 1 ? 0 : (i - 1) * .32);
                AddEffect(shape, run.HeroX, run.HeroY, 48, stats.Attack * .75, 3.2,
                    Math.Cos(a) * 82, Math.Sin(a) * 82, chains: stats.StormStage == 3);
            }
        }
        if (stats.EmberStage > 0)
        {
            var shape = stats.EmberStage switch { 1 => SkillShape.FireField, 2 => SkillShape.FireTrail, _ => SkillShape.Inferno };
            AddEffect(shape, target.X, target.Y, stats.EmberStage == 3 ? 105 : 65, stats.Attack * .6, 3.2);
            if (stats.EmberStage >= 2)
            {
                double angle = Math.Atan2(target.Y - run.HeroY, target.X - run.HeroX);
                for (int i = 1; i <= 3; i++)
                    AddEffect(shape, run.HeroX + Math.Cos(angle) * i * 60, run.HeroY + Math.Sin(angle) * i * 60,
                        stats.EmberStage == 3 ? 70 : 45, stats.Attack * .45, 3.2);
            }
        }
        if (stats.StormStage == 0 && stats.EmberStage == 0)
        {
            AddEffect(SkillShape.Whirlwind, run.HeroX, run.HeroY, 100, stats.Attack * 2, .3);
        }
        if (stats.Epics.Contains(EpicEffect.Echo) && run.Casts % 4 == 0)
            AddEffect(SkillShape.Echo, target.X, target.Y, 100, stats.Attack * 2, .3, delay: .7);
        if (stats.Epics.Contains(EpicEffect.Cinder))
            AddEffect(SkillShape.FireField, target.X, target.Y, 65, stats.Attack * .5, 3);
    }

    private void ResolveDeaths(HeroStats stats)
    {
        var run = State.Run!;
        foreach (var enemy in run.Enemies.Where(x => x.Health <= 0).ToArray())
        {
            run.Enemies.Remove(enemy);
            Loot(enemy);
            double healing = 2 + (stats.Epics.Contains(EpicEffect.Siphon) ? 6 : 0) + run.Rewards.Count(x => x == RewardKind.Recovery) * 3;
            run.Health = Math.Min(stats.MaxHealth, run.Health + healing);
            if (stats.Epics.Contains(EpicEffect.Rewind)) run.SkillCooldown = Math.Max(0, run.SkillCooldown - .8);
            if (stats.EmberStage == 3 && run.Effects.Any(x => x.Shape == SkillShape.Inferno && Distance(x.X, x.Y, enemy.X, enemy.Y) <= x.Radius))
                AddEffect(SkillShape.Burst, enemy.X, enemy.Y, 90, stats.Attack * 1.2, .3);
        }
    }

    private void Hurt(double damage, HeroStats stats) => State.Run!.Health -= damage * (stats.Epics.Contains(EpicEffect.Barrier) ? .75 : 1);

    private void AddEffect(SkillShape shape, double x, double y, double radius, double damage, double duration,
        double vx = 0, double vy = 0, bool chains = false, double delay = 0)
    {
        if (State.Run!.Effects.Count >= 80) return;
        State.Run.Effects.Add(new SkillEffect { Shape = shape, X = x, Y = y, Radius = radius,
            Damage = damage, Remaining = duration, Vx = vx, Vy = vy, Chains = chains, Delay = delay });
    }

    private static double Distance(double x, double y, double otherX, double otherY) => Math.Sqrt(Math.Pow(x - otherX, 2) + Math.Pow(y - otherY, 2));
}
