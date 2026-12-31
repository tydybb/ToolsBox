using System.Text.Json;
using ToolsBox.Core.YuYuFish;

namespace ToolsBox.Core.Tests.YuYuFish;

public sealed class SaveTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "yuyufish-tests-" + Guid.NewGuid().ToString("N"));
    private string SavePath => Path.Combine(_directory, "save.json");

    [Fact]
    public void VisualOnlyAttackRemainsSaveableOnEveryFrame()
    {
        var game = new GameEngine(9);
        game.Start(DungeonKind.Normal, 1);
        var run = game.State.Run!;
        run.SkillCooldown = 10;
        run.Enemies[0].X = run.HeroX + 20; run.Enemies[0].Y = run.HeroY;
        run.Enemies[0].Health = run.Enemies[0].MaxHealth = 1000;
        using var store = new GameSaveStore(SavePath);
        store.Load();
        for (int i = 0; i < 3; i++)
        {
            game.Tick(.05);
            Assert.Contains(run.Effects, effect => effect.Damage == 0 && effect.Remaining > 0);
            store.Save(game.State);
        }
    }

    [Fact]
    public void MidBattleRoundTripPreservesRngAndFutureSimulation()
    {
        var game = GameTests.Equipped(GearSet.Storm, 9);
        game.Start(DungeonKind.Normal, 1);
        for (int i = 0; i < 100; i++) game.Tick(.05);
        using (var store = new GameSaveStore(SavePath)) { store.Load(); store.Save(game.State); }
        using var reopened = new GameSaveStore(SavePath);
        var restored = new GameEngine(reopened.Load()!);
        Assert.Equal(JsonSerializer.Serialize(game.State), JsonSerializer.Serialize(restored.State));
        for (int i = 0; i < 100; i++) { game.Tick(.05); restored.Tick(.05); }
        Assert.Equal(JsonSerializer.Serialize(game.State), JsonSerializer.Serialize(restored.State));
    }

    [Fact]
    public void CorruptPrimaryRecoversBackupAndPreservesDamagedFile()
    {
        using (var store = new GameSaveStore(SavePath))
        {
            store.Load();
            var game = new GameEngine(9);
            store.Save(game.State);
            game.State.Profile.Gold = 100;
            store.Save(game.State);
        }
        File.WriteAllText(SavePath, "broken");
        using var recovered = new GameSaveStore(SavePath);
        Assert.Equal(0, recovered.Load()!.Profile.Gold);
        Assert.NotEmpty(recovered.RecoveryMessage);
        Assert.Single(Directory.GetFiles(_directory, "*.corrupt-*"));
    }

    [Theory]
    [InlineData("{\"Version\":999}")]
    [InlineData("broken")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"Version\":1}")]
    public void InvalidOrFutureSaveNeverBecomesNewOverwriteableProfile(string content)
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(SavePath, content);
        using var store = new GameSaveStore(SavePath);
        Assert.ThrowsAny<Exception>(() => store.Load());
        Assert.Throws<InvalidOperationException>(() => store.Save(new GameState()));
        Assert.Equal(content, File.ReadAllText(SavePath));
    }

    [Fact]
    public void SecondWriterCannotAcquireSameSave()
    {
        using var first = new GameSaveStore(SavePath);
        Assert.Throws<IOException>(() => new GameSaveStore(SavePath));
    }

    [Fact]
    public void InvalidSlotMappingIsRejected()
    {
        var state = new GameState();
        state.Profile.Equipped[GearSlot.Ring] = "common-Weapon";
        Directory.CreateDirectory(_directory);
        File.WriteAllText(SavePath, JsonSerializer.Serialize(state));
        using var store = new GameSaveStore(SavePath);
        Assert.Throws<InvalidDataException>(() => store.Load());
    }

    [Fact]
    public void FutureVersionDoesNotFallBackToOlderBackup()
    {
        using (var store = new GameSaveStore(SavePath))
        { store.Load(); store.Save(new GameState()); store.Save(new GameState()); }
        File.WriteAllText(SavePath, "{\"Version\":999}");
        using var reopened = new GameSaveStore(SavePath);
        Assert.Throws<NotSupportedException>(() => reopened.Load());
        Assert.Equal("{\"Version\":999}", File.ReadAllText(SavePath));
    }

    [Fact]
    public void WrongVersionTypeRecoversBackupAsCorruptData()
    {
        using (var store = new GameSaveStore(SavePath))
        { store.Load(); store.Save(new GameState()); store.Save(new GameState()); }
        File.WriteAllText(SavePath, "{\"Version\":\"broken\"}");
        using var reopened = new GameSaveStore(SavePath);
        Assert.NotNull(reopened.Load());
        Assert.NotEmpty(reopened.RecoveryMessage);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }
}
