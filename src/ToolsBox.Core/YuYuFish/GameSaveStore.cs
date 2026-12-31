using System.Text.Json;

namespace ToolsBox.Core.YuYuFish;

public interface IGameSaveStore : IDisposable
{
    string FilePath { get; }
    string RecoveryMessage { get; }
    GameState? Load();
    void Save(GameState state);
}

/// <summary>Single writer, validated snapshots and atomic replacement on the same volume.</summary>
public sealed class GameSaveStore : IGameSaveStore
{
    private readonly FileStream _lease;
    private bool _canSave;
    private bool _disposed;
    public string FilePath { get; }
    public string RecoveryMessage { get; private set; } = "";
    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ToolsBox", "YuYuFish", "Saves", "save-v1.json");

    public GameSaveStore(string? path = null)
    {
        FilePath = Path.GetFullPath(path ?? DefaultPath);
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        _lease = new FileStream(FilePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    public GameState? Load()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _canSave = false;
        if (!File.Exists(FilePath) && !File.Exists(FilePath + ".bak")) { _canSave = true; return null; }
        GameState state;
        try { state = Read(FilePath); }
        catch (Exception error) when (error is JsonException or InvalidDataException or FileNotFoundException)
        {
            if (!File.Exists(FilePath + ".bak")) throw new InvalidDataException("存档损坏且没有可恢复的备份；已保留原文件。", error);
            state = Read(FilePath + ".bak");
            if (File.Exists(FilePath)) File.Copy(FilePath, FilePath + ".corrupt-" + Guid.NewGuid().ToString("N"));
            File.Copy(FilePath + ".bak", FilePath, true);
            RecoveryMessage = "主存档异常，已恢复上一份备份；原文件已保留。可能损失最近一次保存的进度。";
        }
        _canSave = true;
        return state;
    }

    public void Save(GameState state)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_canSave) throw new InvalidOperationException("读取存档成功前禁止覆盖存档。");
        GameStateValidator.Validate(state);
        string temporary = FilePath + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, state);
            stream.Flush(true);
        }
        if (File.Exists(FilePath)) File.Replace(temporary, FilePath, FilePath + ".bak", true);
        else File.Move(temporary, FilePath);
    }

    private static GameState Read(string path)
    {
        if (new FileInfo(path).Length > 2_000_000) throw new InvalidDataException("存档大小超出限制。");
        using var stream = File.OpenRead(path);
        using var document = JsonDocument.Parse(stream);
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("Version", out var version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int number))
            throw new InvalidDataException("存档缺少版本信息。");
        // Never roll a newer schema back to an older backup.
        if (number != 1) throw new NotSupportedException($"不支持版本 {number} 的存档，已保留文件；请使用对应版本的工具箱。");
        var state = document.RootElement.Deserialize<GameState>() ?? throw new InvalidDataException("存档为空。");
        GameStateValidator.Validate(state);
        return state;
    }

    public void Dispose() { if (_disposed) return; _disposed = true; _lease.Dispose(); }
}
