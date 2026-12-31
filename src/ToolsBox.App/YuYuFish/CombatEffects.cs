using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;
using ToolsBox.Core.YuYuFish;

namespace ToolsBox.App.YuYuFish;

/// <summary>Visual-only spell choreography. Ground marks precede actors; accents and warnings follow them.</summary>
public static class CombatEffects
{
    private static readonly ConcurrentDictionary<string, SolidColorBrush> Brushes = new();
    private static SolidColorBrush B(string color) => Brushes.GetOrAdd(color, c =>
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); brush.Freeze(); return brush;
    });
    private static SolidColorBrush Alpha(string color, double opacity)
    {
        byte alpha = (byte)(Math.Clamp((int)Math.Round(opacity * 16), 0, 16) * 255 / 16);
        return B($"#{alpha:X2}{color.TrimStart('#')}");
    }
    private static readonly ConcurrentDictionary<(string Key, int Frame, int Alpha), ImageBrush> FrameBrushes = new();
    private static void Line(DrawingContext dc, Point a, Point b, string color, double width) => dc.DrawLine(new Pen(B(color), width), a, b);
    private static void Image(DrawingContext dc, string key, double phase, double x, double y, double width, double height, double opacity = 1)
    {
        int alpha = Math.Clamp((int)Math.Round(opacity * 16), 0, 16);
        var brush = FrameBrushes.GetOrAdd((key, CombatArt.FrameIndex(phase, 30, 30), alpha), _ =>
        {
            var result = new ImageBrush(CombatArt.EffectFrame(key, phase)) { Opacity = alpha / 16d, Stretch = Stretch.Fill };
            result.Freeze(); return result;
        });
        dc.DrawRectangle(brush, null, new Rect(x - width / 2, y - height / 2, width, height));
    }

    public static void Rune(DrawingContext dc, double x, double y, double radius, double angle, string color, double opacity = .7)
    {
        var brush = Alpha(color, opacity);
        dc.DrawEllipse(null, new Pen(brush, 1.5), new Point(x, y), radius, radius * .38);
        dc.DrawEllipse(null, new Pen(brush, 1), new Point(x, y), radius * .85, radius * .32);
        for (int i = 0; i < 12; i++)
        {
            double a = angle + i * Math.PI / 6;
            var point = new Point(x + Math.Cos(a) * radius, y + Math.Sin(a) * radius * .38);
            dc.DrawRectangle(brush, null, new Rect(Math.Round(point.X) - 2, Math.Round(point.Y) - 2, 4, 4));
            if (i % 3 == 0) dc.DrawLine(new Pen(brush, 2), point, new Point(x + Math.Cos(a) * radius * .72, y + Math.Sin(a) * radius * .27));
        }
    }

    public static void Sparks(DrawingContext dc, double x, double y, double radius, double time, string color, int count = 14)
    {
        for (int i = 0; i < count; i++)
        {
            double p = (time + i * .618033) % 1;
            double a = i * 2.39996 + time * .7;
            double dx = Math.Cos(a) * radius * (.3 + p * .7), dy = Math.Sin(a) * radius * .45 - p * 15;
            dc.DrawRectangle(Alpha(color, (1 - p) * .8), null,
                new Rect(Math.Round(x + dx), Math.Round(y + dy), i % 3 == 0 ? 3 : 2, 2));
        }
    }

    public static bool IsWind(SkillShape shape) => shape is SkillShape.Tornado or SkillShape.TripleTornado or SkillShape.Thunderstorm;
    public static bool IsFire(SkillShape shape) => shape is SkillShape.FireField or SkillShape.FireTrail or SkillShape.Inferno;
    public static double Duration(SkillEffect effect) => IsWind(effect.Shape) || IsFire(effect.Shape) ? 3.2 :
        effect.Shape == SkillShape.Whirlwind && effect.Radius < 30 ? .18 : effect.Shape == SkillShape.Echo ? .5 : .3;
    public static double Age(SkillEffect effect) => Math.Max(0, Duration(effect) - effect.Remaining);

    // Bound expensive sprite layers; overflow retains a simple ground cue. Delayed effects stay hidden.
    public static IReadOnlyList<SkillEffect> VisibleEffects(DungeonRun run) => run.Effects
        .Where(e => e.Delay <= 0 && e.Remaining > 0)
        .OrderByDescending(e => e.Shape is SkillShape.Thunderstorm or SkillShape.Inferno or SkillShape.Lightning)
        .ThenByDescending(e => e.Radius).Take(24).ToArray();

    public static void Ground(DrawingContext dc, DungeonRun run)
    {
        var detailed = VisibleEffects(run);
        foreach (var extra in run.Effects.Where(e => e.Delay <= 0 && e.Remaining > 0 && !detailed.Contains(e)))
        {
            dc.PushOpacity(.25);
            dc.DrawEllipse(null, new Pen(B(IsFire(extra.Shape) ? "#F3A165" : "#9ADFEF"), 1),
                new Point(extra.X, extra.Y), extra.Radius, extra.Radius);
            dc.Pop();
        }
        foreach (var effect in detailed)
        {
            double x = effect.X, y = effect.Y, t = Age(effect), r = effect.Radius;
            double fade = Math.Clamp(effect.Remaining / .35, 0, 1);
            dc.PushOpacity(fade);
            if (IsWind(effect.Shape))
            {
                bool storm = effect.Shape == SkillShape.Thunderstorm;
                double size = storm ? 112 : effect.Shape == SkillShape.TripleTornado ? 96 : 84;
                Rune(dc, x, y, r, run.Elapsed * 2, storm ? "#B7B5FF" : "#8EE7F1", .5);
                // Three progressively smaller, lifted coils create a travelling vortex silhouette.
                for (int i = 0; i < 3; i++)
                    Image(dc, "TheVortex", t + i * .11, x + Math.Sin(t * 8 + i) * 5, y - 7 - i * 19,
                        size - i * 22, 40 - i * 7, .55 + i * .1);
                Sparks(dc, x, y - 15, size * .62, t, storm ? "#CFC6FF" : "#ADFAFF");
                if (storm) Image(dc, "ElectricShield", t, x, y - 27, size + 12, size * .78, .5);
            }
            else if (IsFire(effect.Shape))
            {
                bool inferno = effect.Shape == SkillShape.Inferno;
                string color = inferno ? "#FFB058" : "#D57D51";
                Rune(dc, x, y, r * .85, -run.Elapsed * .7, color, .45);
                Image(dc, "Magma", t, x, y - 12, r * 1.7, r * .75, .76);
                int flames = inferno ? 5 : effect.Shape == SkillShape.FireTrail ? 3 : 2;
                for (int i = 0; i < flames; i++)
                {
                    double a = i * Math.PI * 2 / flames + .5;
                    Image(dc, "FastPixelFire", t + i * .23, x + Math.Cos(a) * r * .46,
                        y + Math.Sin(a) * r * .18 - 29, inferno ? 46 : 32, inferno ? 66 : 48, .8);
                }
                Sparks(dc, x, y - 20, r, t * .7, "#FFD889", inferno ? 20 : 10);
                if (inferno && t < .65) Image(dc, "Explosion2", t / .65 * .95, x, y - 22, r * 1.6, r * 1.3, .75 * (1 - t / .7));
            }
            else if (effect.Shape == SkillShape.Whirlwind)
            {
                if (r < 30) Image(dc, "Impact", t / .18 * .85, x, y - 14, 45, 45, .9);
                else
                {
                    Rune(dc, x, y, r * .72, t * 8, "#EBD6A1", .6);
                    Image(dc, "Wheel", t / .3, x, y - 16, r * 1.6, r * .9, .82);
                }
            }
            else if (effect.Shape == SkillShape.Burst)
            {
                Rune(dc, x, y, r * Math.Clamp(t / .3, .15, 1), 0, "#FFC88C", .8);
                Image(dc, "Explosion2", t / .3 * .9, x, y - 20, r * 1.8, r * 1.3, .85);
            }
            else if (effect.Shape == SkillShape.Echo)
            {
                Rune(dc, x, y, r * .8, -t * 5, "#93D7EE", .5);
                Image(dc, "ElectricShield", t * 2, x, y - 24, r * 1.4, r * .85, .6);
            }
            dc.Pop();
        }
    }

    public static void Foreground(DrawingContext dc, DungeonRun run)
    {
        foreach (var effect in VisibleEffects(run))
        {
            if (effect.Shape != SkillShape.Lightning) continue;
            double t = Age(effect), fade = Math.Clamp(effect.Remaining / .12, 0, 1);
            dc.PushOpacity(fade);
            var end = new Point(effect.X, effect.Y - 12);
            var source = run.Effects.Where(e => e.Delay <= 0 && e.Remaining > 0 && e.Shape == SkillShape.Thunderstorm)
                .MinBy(e => Math.Pow(e.X - effect.X, 2) + Math.Pow(e.Y - effect.Y, 2));
            var start = source is null ? new Point(effect.X - 16, Math.Max(36, effect.Y - 115)) : new Point(source.X, source.Y - 40);
            Bolt(dc, start, end, run.Elapsed);
            Image(dc, "Impact", t * 3, effect.X, effect.Y - 15, 58, 64, .75);
            Sparks(dc, effect.X, effect.Y - 12, 40, t * 3, "#DBF9FF", 9);
            dc.Pop();
        }
    }

    private static void Bolt(DrawingContext dc, Point start, Point end, double time)
    {
        var points = new List<Point> { start };
        double length = (end - start).Length;
        double phase = Math.Floor(time * 12);
        for (int i = 1; i < 7; i++)
        {
            double p = i / 7d;
            double shift = Math.Sin(i * 13.7 + phase) * Math.Min(15, length * .15);
            points.Add(new Point(start.X + (end.X - start.X) * p + shift, start.Y + (end.Y - start.Y) * p));
        }
        points.Add(end);
        for (int i = 1; i < points.Count; i++)
        {
            Line(dc, points[i - 1], points[i], "#65569EEB", 8);
            Line(dc, points[i - 1], points[i], "#9BCFFF", 3);
            Line(dc, points[i - 1], points[i], "#EDFFFF", 1);
        }
    }

    public static void HeroAura(DrawingContext dc, DungeonRun run, HeroStats stats, double castUntil)
    {
        double x = run.HeroX, y = run.HeroY, t = run.Elapsed;
        if (stats.StormStage > 0)
        {
            Rune(dc, x, y + 3, 22 + stats.StormStage * 5, t * .6, "#8DDCED", .28 + stats.StormStage * .08);
            if (stats.StormStage == 3) Sparks(dc, x, y - 24, 29, t * .6, "#BADEFF", 6);
        }
        if (stats.EmberStage > 0)
        {
            Rune(dc, x, y + 4, 18 + stats.EmberStage * 5, -t * .7, "#E6A26E", .28 + stats.EmberStage * .08);
            if (stats.EmberStage == 3) Sparks(dc, x, y - 14, 27, t * .5, "#FFD49A", 6);
        }
        if (castUntil > t)
        {
            double p = 1 - (castUntil - t) / .48;
            Rune(dc, x, y + 4, 25 + 55 * p, t, stats.EmberStage > 0 ? "#FFC083" : "#BDEAFF", (1 - p) * .7);
        }
    }

    public static void Warning(DrawingContext dc, EnemyState enemy, double time)
    {
        double radius = enemy.DefinitionId == "abyss-frost" ? 120 : 90;
        dc.DrawEllipse(B("#25EB625B"), new Pen(B("#FCA196"), 2), new Point(enemy.TargetX, enemy.TargetY), radius, radius);
        Rune(dc, enemy.TargetX, enemy.TargetY, radius * Math.Clamp(1 - enemy.Telegraph, .1, 1), time, "#FFD1A3", .9);
        Line(dc, new Point(enemy.TargetX - 7, enemy.TargetY), new Point(enemy.TargetX + 7, enemy.TargetY), "#FFE5BB", 2);
        Line(dc, new Point(enemy.TargetX, enemy.TargetY - 5), new Point(enemy.TargetX, enemy.TargetY + 5), "#FFE5BB", 2);
    }
}
