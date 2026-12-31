using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ToolsBox.App.Views;
using ToolsBox.App.YuYuFish;
using ToolsBox.Core.YuYuFish;

namespace ToolsBox.App.Tests.YuYuFish;

public sealed class CombatArtTests
{
    [Fact]
    public Task EveryActorAndSpellHasFrozenCachedAnimationFrames() => WpfTestThread.RunAsync(() =>
    {
        Assert.Equal(GameCatalog.Enemies.Select(e => e.Id).Order(), CombatArt.Enemies.Keys.Order());
        foreach (var actor in CombatArt.Enemies.Values.Append(CombatArt.Hero))
            foreach (bool moving in new[] { false, true })
            {
                var first = CombatArt.ActorFrame(actor, moving, 0);
                Assert.True(first.IsFrozen);
                Assert.Equal(actor.Width, first.PixelWidth);
                Assert.Equal(actor.Height, first.PixelHeight);
                Assert.Same(first, CombatArt.ActorFrame(actor, moving, 0));
                Assert.NotSame(first, CombatArt.ActorFrame(actor, moving, .2));
                for (int i = 0; i < 4; i++) Assert.NotNull(CombatArt.ActorFrame(actor, moving, i / (moving ? 10d : 6d)));
            }
        foreach (var effect in CombatArt.Effects.Values)
            for (int i = 0; i < effect.Frames; i++)
            {
                var frame = CombatArt.EffectFrame(effect.Key, (i + .1) / 30);
                Assert.True(frame.IsFrozen);
                double scale = Math.Min(1, 160d / Math.Max(effect.Width, effect.Height));
                Assert.Equal((int)Math.Round(effect.Width * scale), frame.PixelWidth);
                Assert.Equal((int)Math.Round(effect.Height * scale), frame.PixelHeight);
                Assert.Same(frame, CombatArt.EffectFrame(effect.Key, (i + .1) / 30));
            }
        Assert.True(CombatArt.Sword.IsFrozen);
        Assert.True(CombatArt.HeroHurt.IsFrozen);
        Assert.Equal(0, CombatArt.FrameIndex(double.NaN, 4));
        return Task.CompletedTask;
    });

    [Fact]
    public void PresentationTracksHitsAttacksFacingAndResetsWithoutMutatingSave()
    {
        var run = new DungeonRun { Health = 100, HeroX = 200, HeroY = 180,
            Enemies = [new() { Id = 1, DefinitionId = "skeleton", X = 300, Y = 180, Health = 100 }] };
        var state = new CombatPresentation();
        state.Update(run);
        run.Elapsed = .1; run.HeroX -= 3; run.Health = 90; run.Attacks = 1; run.Casts = 1;
        run.Enemies[0].Health -= 5; run.Enemies[0].X -= 2; run.Enemies[0].Cooldown = 1.8;
        string before = JsonSerializer.Serialize(run);
        state.Update(run);
        Assert.True(state.Hero.Moving);
        Assert.True(state.Hero.FacingLeft);
        Assert.True(state.Hero.HitUntil > run.Elapsed);
        Assert.True(state.Hero.AttackUntil > run.Elapsed);
        Assert.True(state.CastUntil > run.Elapsed);
        Assert.True(state.Enemies[1].Moving);
        Assert.True(state.Enemies[1].AttackUntil > run.Elapsed);
        double end = state.Hero.HitUntil;
        state.Update(run); // A paused redraw must not advance or erase transient motion.
        Assert.Equal(end, state.Hero.HitUntil);
        Assert.True(state.Hero.Moving);
        Assert.Equal(before, JsonSerializer.Serialize(run));
        run.Enemies.Clear(); run.Elapsed = .2; state.Update(run);
        Assert.Empty(state.Enemies);
        state.Update(new DungeonRun { Health = 100 });
        Assert.Equal(0, state.Hero.AttackUntil);
        Assert.Equal(0, state.CastUntil);
        Assert.False(state.Hero.Moving);
    }

    [Fact]
    public void SpellBudgetExcludesDelayedAndExpiredEffects()
    {
        var run = new DungeonRun();
        for (int i = 0; i < 80; i++) run.Effects.Add(new() { Shape = SkillShape.FireField, Remaining = 2 });
        run.Effects.Add(new() { Shape = SkillShape.Lightning, Remaining = .3 });
        run.Effects.Add(new() { Shape = SkillShape.Echo, Remaining = .3, Delay = .2 });
        run.Effects.Add(new() { Shape = SkillShape.Inferno, Remaining = 0 });
        var visible = CombatEffects.VisibleEffects(run);
        Assert.Equal(24, visible.Count);
        Assert.Contains(visible, e => e.Shape == SkillShape.Lightning);
        Assert.DoesNotContain(visible, e => e.Delay > 0 || e.Remaining <= 0);
    }

    [Fact]
    public Task SetTiersRenderDistinctRealSkillsAndExportComparison() => WpfTestThread.RunAsync(() =>
    {
        var models = new List<YuYuFishViewModel>();
        var grid = new Grid { Background = new SolidColorBrush(Color.FromRgb(20, 20, 26)), Margin = new Thickness(12) };
        for (int i = 0; i < 3; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < 2; i++) grid.RowDefinitions.Add(new RowDefinition());
        var window = new Window { Content = grid, Background = grid.Background };
        try
        {
            foreach (var set in new[] { GearSet.Storm, GearSet.Ember })
                for (int stage = 1; stage <= 3; stage++)
                {
                    var vm = CreateFight(set, stage * 3); models.Add(vm);
                    for (int i = 0; i < (set == GearSet.Storm ? 28 : 6); i++) vm.Advance(.05);
                    SkillShape expected = set == GearSet.Storm ? stage switch { 1 => SkillShape.Tornado, 2 => SkillShape.TripleTornado, _ => SkillShape.Thunderstorm }
                        : stage switch { 1 => SkillShape.FireField, 2 => SkillShape.FireTrail, _ => SkillShape.Inferno };
                    Assert.Contains(vm.Game.State.Run!.Effects, e => e.Shape == expected);
                    var body = new StackPanel();
                    var title = new TextBlock { Text = $"{GameCatalog.SetName(set)}  {stage * 3}/9", Foreground = new SolidColorBrush(set == GearSet.Storm ? Color.FromRgb(160, 221, 244) : Color.FromRgb(244, 182, 116)), FontSize = 22, Margin = new Thickness(12, 18, 0, 12) };
                    body.Children.Add(title);
                    body.Children.Add(new Viewbox { Child = new PixelBattlefield { DataContext = vm, Width = 700, Height = 360 }, Stretch = Stretch.Uniform });
                    body.Children.Add(new TextBlock { Text = vm.BuildText, Foreground = Brushes.Wheat, FontSize = 13, Margin = new Thickness(12, 12, 8, 0), TextWrapping = TextWrapping.Wrap });
                    var card = new Border { Child = body, BorderBrush = Brushes.DimGray, BorderThickness = new Thickness(1), Margin = new Thickness(6) };
                    Grid.SetColumn(card, stage - 1); Grid.SetRow(card, set == GearSet.Storm ? 0 : 1); grid.Children.Add(card);
                }
            WpfTestSnapshot.SaveWindowContent(window, 1500, 820, "combat-set-comparison.png");
        }
        finally { window.Close(); foreach (var vm in models) vm.Dispose(); }
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(GearSet.Storm)]
    [InlineData(GearSet.Ember)]
    public Task AnimatedNinePieceFightRendersAndPauseIsPixelStable(GearSet set) => WpfTestThread.RunAsync(() =>
    {
        using var vm = CreateFight(set, 9);
        var field = new PixelBattlefield { DataContext = vm, Width = 700, Height = 360 };
        var encoder = new GifBitmapEncoder();
        var watch = Stopwatch.StartNew();
        var renderTimes = new List<double>();
        for (int frame = 0; frame < 30; frame++)
        {
            vm.Advance(.1);
            field.InvalidateVisual();
            var renderWatch = Stopwatch.StartNew();
            var rendered = Render(field);
            renderWatch.Stop();
            if (frame >= 2) renderTimes.Add(renderWatch.Elapsed.TotalMilliseconds);
            var metadata = new BitmapMetadata("gif");
            metadata.SetQuery("/grctlext/Delay", (ushort)10);
            metadata.SetQuery("/grctlext/Disposal", (byte)2);
            encoder.Frames.Add(BitmapFrame.Create(rendered, null, metadata, null));
            if (frame == (set == GearSet.Storm ? 14 : 3)) SavePng(rendered, $"combat-{set}-9.png");
        }
        watch.Stop();
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, $"combat-{set}-render-time.txt"), $"30 offscreen 700x360 frames: {watch.Elapsed.TotalMilliseconds:F0} ms; includes first-use decoding and GIF frame creation; not a real-time FPS benchmark.\n" +
            $"Warm offscreen rendering only: median {renderTimes.Order().ElementAt(renderTimes.Count / 2):F2} ms; p95 {renderTimes.Order().ElementAt((int)(renderTimes.Count * .95)):F2} ms; excludes GIF conversion and first 2 frames. This is software rendering, not a desktop/GPU frame-rate guarantee.");
        SaveTimedGif(encoder, Path.Combine(AppContext.BaseDirectory, $"combat-{set}-9.gif"));
        vm.Game.Paused = true;
        string saved = JsonSerializer.Serialize(vm.Game.State);
        field.InvalidateVisual(); var first = Render(field);
        vm.Advance(.2); field.InvalidateVisual(); var second = Render(field);
        var a = new byte[700 * 360 * 4]; var b = new byte[a.Length];
        first.CopyPixels(a, 700 * 4, 0); second.CopyPixels(b, 700 * 4, 0);
        Assert.Equal(a, b);
        Assert.Equal(saved, JsonSerializer.Serialize(vm.Game.State));
        return Task.CompletedTask;
    });

    [Fact]
    public Task AllMonsterTypesAndBossWarningRender() => WpfTestThread.RunAsync(() =>
    {
        using var vm = CreateFight(GearSet.Storm, 0);
        var run = vm.Game.State.Run!;
        run.HeroX = 72; run.HeroY = 205; run.Enemies.Clear();
        for (int i = 0; i < GameCatalog.Enemies.Count; i++)
        {
            var definition = GameCatalog.Enemies[i];
            run.Enemies.Add(new EnemyState { Id = i + 1, DefinitionId = definition.Id, X = 155 + i * 76, Y = 200,
                Rank = i >= 3 ? EnemyRank.Boss : EnemyRank.Normal, Health = 100, MaxHealth = 100 });
        }
        var field = new PixelBattlefield { Width = 700, Height = 360, DataContext = vm };
        SavePng(Render(field), "combat-character-lineup.png");
        run.Enemies[^1].Telegraph = .6; run.Enemies[^1].TargetX = 410; run.Enemies[^1].TargetY = 240;
        field.InvalidateVisual(); SavePng(Render(field), "combat-boss-warning.png");
        return Task.CompletedTask;
    });

    private static YuYuFishViewModel CreateFight(GearSet set, int pieces)
    {
        var vm = new YuYuFishViewModel(new MemoryStore(), false);
        foreach (var slot in Enum.GetValues<GearSlot>().Take(pieces))
        { string id = $"{set}-{slot}"; vm.Game.GrantItem(id); vm.Game.Equip(id); }
        vm.StartNormalCommand.Execute(null);
        var run = vm.Game.State.Run!;
        run.HeroX = 260; run.HeroY = 205;
        run.Enemies = [
            new() { Id = 1, DefinitionId = "warden", Rank = EnemyRank.Boss, X = 400, Y = 205, Health = 100000, MaxHealth = 100000, SpecialCooldown = 100 },
            new() { Id = 2, DefinitionId = "skeleton", X = 455, Y = 160, Health = 100000, MaxHealth = 100000 },
            new() { Id = 3, DefinitionId = "abyss-flame", Rank = EnemyRank.Boss, X = 510, Y = 250, Health = 100000, MaxHealth = 100000, SpecialCooldown = 100 }
        ];
        return vm;
    }
    private static RenderTargetBitmap Render(FrameworkElement view)
    {
        view.Measure(new Size(700, 360)); view.Arrange(new Rect(0, 0, 700, 360)); view.UpdateLayout();
        var bitmap = new RenderTargetBitmap(700, 360, 96, 96, PixelFormats.Pbgra32); bitmap.Render(view); return bitmap;
    }
    private static void SaveTimedGif(GifBitmapEncoder encoder, string path)
    {
        // WIC ignores per-frame delay metadata when encoding these bitmap frames.
        // Keep all image data intact and set the GIF playback control blocks explicitly.
        using var stream = new MemoryStream(); encoder.Save(stream);
        var data = stream.ToArray();
        int header = 13 + ((data[10] & 128) == 0 ? 0 : 3 * (1 << ((data[10] & 7) + 1)));
        int position = header, controls = 0;
        void SkipBlocks() { while (data[position] != 0) position += 1 + data[position]; position++; }
        while (data[position] != 0x3B)
        {
            if (data[position] == 0x21)
            {
                if (data[position + 1] == 0xF9)
                {
                    Assert.Equal(4, data[position + 2]);
                    data[position + 3] = (byte)((data[position + 3] & 3) | 8);
                    data[position + 4] = 10; data[position + 5] = 0; controls++;
                }
                position += 2; SkipBlocks();
            }
            else
            {
                Assert.Equal(0x2C, data[position]);
                byte packed = data[position + 9]; position += 10;
                if ((packed & 128) != 0) position += 3 * (1 << ((packed & 7) + 1));
                position++; SkipBlocks();
            }
        }
        Assert.Equal(30, controls);
        using var output = File.Create(path);
        output.Write(data, 0, header);
        output.Write(new byte[] { 0x21, 0xFF, 11 });
        output.Write(System.Text.Encoding.ASCII.GetBytes("NETSCAPE2.0"));
        output.Write(new byte[] { 3, 1, 0, 0, 0 }); // Infinite playback loop.
        output.Write(data, header, data.Length - header);
    }

    private static void SavePng(BitmapSource image, string name)
    {
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
        using var output = File.Create(Path.Combine(AppContext.BaseDirectory, name)); encoder.Save(output);
    }
    private sealed class MemoryStore : IGameSaveStore
    {
        public string FilePath => "isolated-combat-art-test";
        public string RecoveryMessage => "";
        public GameState? Load() => null;
        public void Save(GameState state) { }
        public void Dispose() { }
    }
}
