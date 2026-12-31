using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ToolsBox.Core.WorkCountdown;

namespace ToolsBox.App.HolidayCalendar;

internal sealed record CachedHolidayYear(HolidayYearData Data, string Source, string SourceKind, DateTimeOffset UpdatedAt);
internal sealed record HolidayCalendarLoad(IReadOnlyList<CachedHolidayYear> Years, IReadOnlyList<string> Warnings);

/// <summary>Current-user data independent of the executable; replacement is atomic for resident readers.</summary>
public sealed class HolidayCalendarStore
{
    private const int MaximumCacheBytes = 1_048_576;
    private const int MaximumYearFiles = 128;
    private readonly string _directory;
    private readonly string _mutexName;

    public HolidayCalendarStore(string? directory = null)
    {
        _directory = Path.GetFullPath(directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ToolsBox", "calendar"));
        _mutexName = "Local\\ToolsBox.HolidayCalendar." + Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(_directory.ToUpperInvariant())));
    }

    internal HolidayCalendarLoad Load()
    {
        var years = new List<CachedHolidayYear>();
        var warnings = new List<string>();
        try
        {
            if (!Directory.Exists(_directory))
            {
                if (File.Exists(_directory)) warnings.Add("日历缓存路径无法作为目录读取，已保留可用日历。");
                return new(years.AsReadOnly(), warnings.AsReadOnly());
            }

            string[] paths = Directory.EnumerateFiles(_directory, "*.json").Take(MaximumYearFiles + 1)
                .Order(StringComparer.OrdinalIgnoreCase).ToArray();
            if (paths.Length > MaximumYearFiles) warnings.Add("本地日历文件超过 128 个，仅读取前 128 个年度文件。");
            foreach (string path in paths.Take(MaximumYearFiles))
            {
                string name = Path.GetFileName(path);
                try
                {
                    string stem = Path.GetFileNameWithoutExtension(path);
                    if (stem.Length != 4 || !int.TryParse(stem, NumberStyles.None, CultureInfo.InvariantCulture, out int year)
                        || year < 1900 || year > 9998)
                        throw new InvalidDataException("文件名应为四位年份。");
                    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    if (stream.Length > MaximumCacheBytes) throw new InvalidDataException("缓存文件过大。");
                    using var document = JsonDocument.Parse(ReadLimited(stream));
                    JsonElement root = document.RootElement;
                    if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("formatVersion", out var version)
                        || !version.TryGetInt32(out int formatVersion) || formatVersion != 1
                        || !root.TryGetProperty("calendar", out var calendar)
                        || !root.TryGetProperty("sourceKind", out var kind) || kind.ValueKind != JsonValueKind.String
                        || !root.TryGetProperty("source", out var source) || source.ValueKind != JsonValueKind.String
                        || !root.TryGetProperty("updatedAt", out var updatedAt) || !updatedAt.TryGetDateTimeOffset(out var updated))
                        throw new InvalidDataException("缓存结构或版本无效。");
                    string kindText = kind.GetString()!;
                    string sourceText = source.GetString()!;
                    if (kindText is not ("联网更新" or "手动导入") || sourceText.Length is 0 or > 512
                        || sourceText.Any(char.IsControl))
                        throw new InvalidDataException("缓存来源信息无效。");
                    var data = HolidayYearData.Parse(calendar.GetRawText(), year);
                    years.Add(new(data, sourceText, kindText, updated));
                }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException
                                              or InvalidOperationException or FormatException)
                {
                    warnings.Add($"{name} 无法读取或格式损坏，已保留内置或上次有效日历。");
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            warnings.Add("无法读取本地日历目录，已保留内置或上次有效日历。");
        }
        return new(years.AsReadOnly(), warnings.AsReadOnly());
    }

    internal void Save(CachedHolidayYear value, CancellationToken cancellationToken)
    {
        // Parse a normalized representation before taking a lock or touching an existing year.
        string json = value.Data.ToJson();
        HolidayYearData.Parse(json, value.Data.Year);
        using var calendarDocument = JsonDocument.Parse(json);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            formatVersion = 1,
            calendar = calendarDocument.RootElement,
            sourceKind = value.SourceKind,
            source = value.Source,
            updatedAt = value.UpdatedAt
        }, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        if (bytes.Length > MaximumCacheBytes) throw new InvalidDataException("日历缓存超过大小限制。");
        cancellationToken.ThrowIfCancellationRequested();
        using var mutex = new Mutex(false, _mutexName);
        bool acquired;
        try { acquired = mutex.WaitOne(TimeSpan.FromSeconds(2)); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired) throw new IOException("日历正在被其他工具箱进程更新，请稍后重试。");
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(_directory);
            string path = Path.Combine(_directory, $"{value.Data.Year:D4}.json");
            if (!File.Exists(path) && Directory.EnumerateFiles(_directory, "*.json").Take(MaximumYearFiles).Count() >= MaximumYearFiles)
                throw new InvalidDataException("本地日历已达到 128 个年度文件的限制。");
            string temporary = Path.Combine(_directory, $"{value.Data.Year:D4}.{Guid.NewGuid():N}.tmp");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes);
                    stream.Flush(true);
                }
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(temporary, path, true);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
        finally { mutex.ReleaseMutex(); }
    }

    private static byte[] ReadLimited(Stream stream)
    {
        using var output = new MemoryStream();
        byte[] buffer = new byte[8192];
        int read;
        while ((read = stream.Read(buffer)) != 0)
        {
            if (output.Length + read > MaximumCacheBytes) throw new InvalidDataException("缓存文件过大。");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }
}
