using System.Windows;
using System.Windows.Media;
using ToolsBox.Core.YuYuFish;

namespace ToolsBox.App.YuYuFish;

public sealed partial class PixelBattlefield
{
    private readonly CombatPresentation _presentation = new();
    private readonly System.Diagnostics.Stopwatch _campClock = System.Diagnostics.Stopwatch.StartNew();

    private void DrawHero(DrawingContext dc, double x, double y, double time, bool active)
    {
        var motion = _presentation.Hero;
        var run = (DataContext as YuYuFishViewModel)?.Game.State.Run;
        bool moving = active && motion.Moving;
        bool hit = run is not null && motion.HitUntil > time;
        bool attack = run is not null && motion.AttackUntil > time;
        var frame = hit ? CombatArt.HeroHurt : CombatArt.ActorFrame(CombatArt.Hero, moving, time);
        dc.DrawEllipse(Brush("#900C0D12"), null, new Point(x, y + 2), 19, 6);
        dc.PushTransform(new TranslateTransform(Math.Round(x), Math.Round(y)));
        dc.PushTransform(new ScaleTransform(motion.FacingLeft ? -1 : 1, 1));
        double lean = attack ? Math.Sin((.24 - (motion.AttackUntil - time)) / .24 * Math.PI) * 5 : 0;
        dc.DrawImage(frame, new Rect(-16 + lean, -56, 32, 56));
        dc.PushTransform(new RotateTransform(attack ? -75 + (1 - (motion.AttackUntil - time) / .24) * 150 : 12, 12, -20));
        dc.DrawImage(CombatArt.Sword, new Rect(7, -44, 14, 41));
        dc.Pop(); dc.Pop(); dc.Pop();
        if (hit) CombatEffects.Sparks(dc, x, y - 30, 28, time * 3, "#FFD9B4", 8);
    }

    private void DrawEnemy(DrawingContext dc, EnemyState enemy, double time)
    {
        var sprite = CombatArt.Enemies[enemy.DefinitionId];
        _presentation.Enemies.TryGetValue(enemy.Id, out var motion);
        double scale = sprite.Scale + (enemy.Rank == EnemyRank.Elite ? 1 : 0);
        double width = sprite.Width * scale, height = sprite.Height * scale;
        double x = Math.Round(enemy.X), y = Math.Round(enemy.Y);
        bool attacking = motion?.AttackUntil > time;
        double lunge = attacking ? Math.Sin((.2 - (motion!.AttackUntil - time)) / .2 * Math.PI) * 5 : 0;
        dc.DrawEllipse(Brush("#900C0D12"), null, new Point(x, y + 2), width * .4, 6);
        if (enemy.Rank != EnemyRank.Normal)
            CombatEffects.Rune(dc, x, y + 1, width * .6, time * .25, enemy.Rank == EnemyRank.Boss ? "#EBC382" : "#A4B0E0", .32);
        dc.PushTransform(new TranslateTransform(x, y));
        dc.PushTransform(new ScaleTransform(motion?.FacingLeft == true ? -1 : 1, 1));
        dc.DrawImage(CombatArt.ActorFrame(sprite, motion?.Moving == true, time + enemy.Id * .13), new Rect(-width / 2 + lunge, -height, width, height));
        dc.Pop(); dc.Pop();
        if (motion?.HitUntil > time) CombatEffects.Sparks(dc, x, y - height * .6, width * .55, time * 4, "#FFE8B3", 6);
    }

    private static void DrawEnemyHealth(DrawingContext dc, EnemyState enemy)
    {
        var sprite = CombatArt.Enemies[enemy.DefinitionId];
        double height = sprite.Height * (sprite.Scale + (enemy.Rank == EnemyRank.Elite ? 1 : 0));
        double top = Math.Max(48, enemy.Y - height - 8);
        double width = enemy.Rank == EnemyRank.Boss ? 74 : enemy.Rank == EnemyRank.Elite ? 48 : 32;
        Rect(dc, enemy.X - width / 2 - 1, top - 1, width + 2, 6, "#19171D");
        Rect(dc, enemy.X - width / 2, top, width, 4, "#43353D");
        Rect(dc, enemy.X - width / 2, top, width * Math.Clamp(enemy.Health / enemy.MaxHealth, 0, 1), 4,
            enemy.Rank == EnemyRank.Boss ? "#E8B675" : "#CC7A85");
        if (enemy.Rank != EnemyRank.Normal)
            Text(dc, (enemy.Rank == EnemyRank.Elite ? "精英·" : "") + GameCatalog.Enemy(enemy.DefinitionId).Name,
                Math.Clamp(enemy.X - 38, 8, 580), top - 18, 11, "#F0D6A4");
    }
}
