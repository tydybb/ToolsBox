using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ToolsBox.Core.YuYuFish;

namespace ToolsBox.App.YuYuFish;

/// <summary>Animated combat sprites and spells with optional locally licensed Dark Fantasy scenery.</summary>
public sealed partial class PixelBattlefield : FrameworkElement
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SolidColorBrush> BrushesByColor = new();
    private YuYuFishViewModel? _subscribed;
    public PixelBattlefield()
    {
        SnapsToDevicePixels = true;
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
        DataContextChanged += (_, _) => { Detach(); if (IsLoaded) Attach(); InvalidateVisual(); };
    }
    private void Attach()
    {
        Detach();
        _subscribed = DataContext as YuYuFishViewModel;
        if (_subscribed is not null) _subscribed.FrameChanged += OnFrame;
    }
    private void Detach() { if (_subscribed is not null) _subscribed.FrameChanged -= OnFrame; _subscribed = null; }
    private void OnFrame(object? sender, EventArgs e) => InvalidateVisual();

    private static SolidColorBrush Brush(string color)
    {
        if (!BrushesByColor.TryGetValue(color, out var brush))
        { brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); brush.Freeze(); BrushesByColor[color] = brush; }
        return brush;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)));
        dc.PushTransform(new ScaleTransform(ActualWidth / 700, ActualHeight / 360));
        var vm = DataContext as YuYuFishViewModel;
        var run = vm?.Game.State.Run;
        bool abyss = run?.Kind == DungeonKind.Abyss;
        if (DarkFantasyArt.IsEnabled) DrawRuins(dc, run?.Kind ?? DungeonKind.Normal);
        else
        {
        Rect(dc, 0, 0, 700, 360, abyss ? "#171321" : "#142225");
        for (int row = 0; row < 12; row++)
            for (int col = 0; col < 22; col++)
            {
                int x = col * 34 + (row % 2 == 0 ? 0 : -17), y = row * 32;
                Rect(dc, x + 1, y + 1, 32, 30, abyss ? "#211C30" : "#1C3031");
                if ((row * 7 + col * 11) % 13 == 0)
                { Rect(dc, x + 7, y + 22, 12, 3, abyss ? "#392C49" : "#335147"); Rect(dc, x + 10, y + 19, 3, 6, abyss ? "#483758" : "#43604B"); }
            }
        // Ruined columns and a portal give the arena a consistent landmark.
        foreach (int x in new[] { 26, 650 })
        {
            Rect(dc, x, 24, 24, 44, "#3B4147"); Rect(dc, x - 5, 20, 34, 9, "#616165");
            Rect(dc, x + 5, 32, 4, 32, "#777575"); Rect(dc, x - 4, 65, 32, 8, "#35373E");
            Rect(dc, x + 9, 47, 8, 14, abyss ? "#C49DF4" : "#F3C377");
            Rect(dc, x + 11, 43, 4, 11, "#F8E7B5");
        }
        Rect(dc, 585, 110, 60, 106, "#3A3D48"); Rect(dc, 593, 118, 44, 98, abyss ? "#67428D" : "#213D42");
        Rect(dc, 602, 126, 26, 90, abyss ? "#B48AE0" : "#4C7070"); Rect(dc, 610, 132, 10, 80, abyss ? "#DFC4F6" : "#86AAA0");
        }
        if (run is not null)
        {
            _presentation.Update(run);
            CombatEffects.Ground(dc, run);
            CombatEffects.HeroAura(dc, run, vm!.Game.Stats, _presentation.CastUntil);
            bool heroDrawn = false;
            foreach (var enemy in run.Enemies.OrderBy(e => e.Y))
            {
                if (!heroDrawn && run.HeroY < enemy.Y)
                {
                    DrawHero(dc, run.HeroX, run.HeroY, run.Elapsed, run.Phase == RunPhase.Fighting);
                    heroDrawn = true;
                }
                DrawEnemy(dc, enemy, run.Elapsed);
            }
            if (!heroDrawn) DrawHero(dc, run.HeroX, run.HeroY, run.Elapsed, run.Phase == RunPhase.Fighting);
            CombatEffects.Foreground(dc, run);
            foreach (var enemy in run.Enemies)
            {
                if (enemy.Telegraph > 0) CombatEffects.Warning(dc, enemy, run.Elapsed);
                DrawEnemyHealth(dc, enemy);
            }
            var stats = vm.Game.Stats;
            string storm = stats.StormStage > 0 ? $"终焉雷暴 {stats.StormStage * 3}/9 · " + (stats.StormStage == 3 ? "雷暴连锁" : stats.StormStage == 2 ? "三重龙卷" : "飞行龙卷") : "";
            string ember = stats.EmberStage > 0 ? $"余烬行者 {stats.EmberStage * 3}/9 · " + (stats.EmberStage == 3 ? "炼狱爆燃" : stats.EmberStage == 2 ? "三段火径" : "持续火池") : "";
            if (storm.Length + ember.Length > 0)
            {
                Rect(dc, 0, 336, 700, 24, "#D918181F");
                Text(dc, string.Join("   /   ", new[] { storm, ember }.Where(x => x.Length > 0)), 16, 340, 11, "#DAC9A8");
            }
            Text(dc, "YU YU FISH / " + GameCatalog.DungeonName(run.Kind), 18, 14, 12, "#B3CBC5");
            Text(dc, $"{(int)run.Elapsed / 60:00}:{(int)run.Elapsed % 60:00}", 635, 14, 12, "#B3CBC5");
            if (run.Phase != RunPhase.Fighting || vm?.Game.Paused == true)
            {
                string title = run.Phase switch { RunPhase.Victory => "归来，带着战利品", RunPhase.Defeat => "歇一会儿，再出发", RunPhase.Reward => "选择一份旅途祝福", _ => "旅途已暂停" };
                Rect(dc, 182, 280, 336, 50, "#152027");
                Text(dc, title, 214, 292, 19, "#ECD4A0");
            }
        }
        else
        {
            _presentation.Update(null);
            DrawHero(dc, 310, 238, _campClock.Elapsed.TotalSeconds, false);
            Text(dc, "予 与 鱼", 265, 105, 32, "#E8D9B3");
            Text(dc, "把一场小小冒险，藏进日常。", 233, 151, 15, "#96B4AE");
            Text(dc, "选择普通副本开始，战斗会自动进行", 217, 280, 14, "#CBD7CB");
        }
        dc.Pop(); dc.Pop();
    }

    private static void DrawRuins(DrawingContext dc, DungeonKind kind)
    {
        Rect(dc, 0, 0, 700, 360, "#151517");
        // The supplied tiles are a 3x3 atlas: retain its edges and repeat only the centre.
        for (int row = 0; row < 11; row++)
            for (int col = 0; col < 22; col++)
                dc.DrawImage(DarkFantasyArt.FloorCell(col == 0 ? 0 : col == 21 ? 2 : 1,
                    row == 0 ? 0 : row == 10 ? 2 : 1), new Rect(col * 32, row * 32 + 8, 32, 32));
        dc.PushOpacity(.42);
        Rect(dc, 0, 0, 700, 360, kind == DungeonKind.Abyss ? "#241724" : kind == DungeonKind.Otherworld ? "#182526" : "#141519");
        dc.Pop();
        DrawProp(dc, "Pillar", 12, 35, 64);
        DrawProp(dc, "Pillar", 624, 35, 64);
        DrawProp(dc, kind == DungeonKind.Normal ? "Arch" : "Gate", 568, 93, 96);
        DrawProp(dc, kind == DungeonKind.Abyss ? "Crystal" : "Altar", 315, 25, 64);
        DrawProp(dc, "Bones", 30, 274, 64);
        DrawProp(dc, "Book", 599, 270, 64);
        foreach (var point in new[] { new Point(84, 58), new Point(548, 58), new Point(106, 291), new Point(548, 291) })
            DrawProp(dc, "Candle", point.X, point.Y, 32);
        Rect(dc, 0, 0, 700, 32, "#17171C");
        Rect(dc, 0, 358, 700, 2, "#75624B");
    }

    private static void DrawProp(DrawingContext dc, string key, double x, double y, double size) =>
        dc.DrawImage(DarkFantasyArt.Get(key), new Rect(x, y, size, size));

    private static void Rect(DrawingContext dc, double x, double y, double width, double height, string color) =>
        dc.DrawRectangle(Brush(color), null, new Rect(Math.Round(x), Math.Round(y), Math.Max(0, Math.Round(width)), Math.Max(0, Math.Round(height))));
    private static void Text(DrawingContext dc, string value, double x, double y, double size, string color) =>
        dc.DrawText(new FormattedText(value, CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
            new Typeface("Microsoft YaHei"), size, Brush(color), 1), new Point(x, y));
}
