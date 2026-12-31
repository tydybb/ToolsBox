using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using ToolsBox.Core.WorkCountdown;

namespace ToolsBox.App.HolidayCalendar;

public interface IHolidayCalendarService
{
    HolidayCalendarStatus LoadLocal();
    Task<HolidayCalendarStatus> UpdateYearAsync(int year, CancellationToken cancellationToken = default);
    Task<HolidayCalendarStatus> ImportAsync(string path, CancellationToken cancellationToken = default);
}

public sealed record HolidayCalendarEntry(int Year, string Source, string SourceKind, DateTimeOffset? UpdatedAt);
public sealed record HolidayCalendarStatus(WorkCalendarSnapshot Calendar, IReadOnlyList<HolidayCalendarEntry> Entries,
    IReadOnlyList<string> Warnings);

/// <summary>Only explicit update requests use the network; polling loads locally cached, validated data.</summary>
public sealed class HolidayCalendarService : IHolidayCalendarService
{
    private const int MaximumBytes = 262144;
    private static readonly HttpClient SharedClient = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly HolidayCalendarStore _store;
    private readonly HttpClient _client;
    private readonly Action<WorkCalendarSnapshot>? _apply;
    private readonly object _gate = new();
    private readonly Dictionary<int, CachedHolidayYear> _lastGood = [];
    private readonly Queue<WorkCalendarSnapshot> _pendingPublications = new();
    private WorkCalendarSnapshot _calendar = WorkCalendarSnapshot.BuiltIn;
    private string? _fingerprint;
    private bool _publishing;

    public HolidayCalendarService(HolidayCalendarStore? store = null, HttpClient? client = null,
        Action<WorkCalendarSnapshot>? apply = null)
    {
        _store = store ?? new HolidayCalendarStore();
        _client = client ?? SharedClient;
        _apply = apply;
    }

    public HolidayCalendarStatus LoadLocal()
    {
        HolidayCalendarStatus status;
        lock (_gate)
        {
            var loaded = _store.Load();
            var warnings = loaded.Warnings.ToList();
            var loadedYears = loaded.Years.Select(value => value.Data.Year).ToHashSet();
            foreach (var previous in _lastGood.Values)
                if (!loadedYears.Contains(previous.Data.Year))
                    warnings.Add($"{previous.Data.Year} 年缓存暂不可用，继续使用上次有效数据。");
            foreach (var value in loaded.Years) _lastGood[value.Data.Year] = value;

            string fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",
                _lastGood.OrderBy(pair => pair.Key).Select(pair => pair.Value.Data.ToJson())))));
            if (!string.Equals(_fingerprint, fingerprint, StringComparison.Ordinal))
            {
                var replacement = WorkCalendarSnapshot.Create(_lastGood.Values.Select(value => value.Data));
                _calendar = replacement;
                _fingerprint = fingerprint;
                if (_apply is not null) _pendingPublications.Enqueue(replacement);
            }
            var entries = new Dictionary<int, HolidayCalendarEntry>
            {
                [2026] = new(2026, "内置中国大陆 2026 年节假日与调休安排", "内置", null)
            };
            foreach (var value in _lastGood.Values)
                entries[value.Data.Year] = new(value.Data.Year, value.Source, value.SourceKind, value.UpdatedAt);
            status = new(_calendar, Array.AsReadOnly(entries.Values.OrderBy(entry => entry.Year).ToArray()),
                Array.AsReadOnly(warnings.Distinct().ToArray()));
        }
        PublishPending();
        return status;
    }

    // Publish after committing state and releasing the data lock: callbacks may reload locally.
    // A single publisher preserves ordering if another caller commits while notification is running.
    private void PublishPending()
    {
        if (_apply is null) return;
        lock (_gate)
        {
            if (_publishing || _pendingPublications.Count == 0) return;
            _publishing = true;
        }
        try
        {
            while (true)
            {
                WorkCalendarSnapshot next;
                lock (_gate)
                {
                    if (_pendingPublications.Count == 0) { _publishing = false; return; }
                    next = _pendingPublications.Dequeue();
                }
                _apply(next);
            }
        }
        catch
        {
            lock (_gate)
            {
                _publishing = false;
                if (!_pendingPublications.Contains(_calendar)) _pendingPublications.Enqueue(_calendar);
            }
            throw;
        }
    }

    public async Task<HolidayCalendarStatus> ImportAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            8192, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (input.Length > MaximumBytes) throw new InvalidDataException("日历文件不能超过 256 KiB。");
        var data = HolidayYearData.Parse(await ReadUtf8Async(input, cancellationToken).ConfigureAwait(false));
        cancellationToken.ThrowIfCancellationRequested();
        var cached = new CachedHolidayYear(data, Path.GetFileName(path), "手动导入", DateTimeOffset.UtcNow);
        await Task.Run(() => _store.Save(cached, cancellationToken), cancellationToken).ConfigureAwait(false);
        return LoadLocal();
    }

    public async Task<HolidayCalendarStatus> UpdateYearAsync(int year, CancellationToken cancellationToken = default)
    {
        if (year < 1900 || year > 9998) throw new InvalidDataException("请输入 1900—9998 之间的四位年份。");
        cancellationToken.ThrowIfCancellationRequested();
        string yearText = year.ToString(CultureInfo.InvariantCulture);
        string[] sources =
        [
            $"https://raw.githubusercontent.com/NateScarlet/holiday-cn/master/{yearText}.json",
            $"https://cdn.jsdelivr.net/gh/NateScarlet/holiday-cn@master/{yearText}.json"
        ];
        Exception? lastError = null;
        int notFoundCount = 0;
        foreach (string source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            HolidayYearData data;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, source);
                request.Headers.UserAgent.ParseAdd("BaogeToolsBox/1.0 (holiday-calendar)");
                using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                    .ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    notFoundCount++;
                    lastError = new InvalidDataException($"{year} 年日历尚未发布，或数据源暂未提供该年度数据。");
                    continue;
                }
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > MaximumBytes)
                    throw new InvalidDataException("日历响应超过 256 KiB，已拒绝更新。");
                await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
                data = HolidayYearData.Parse(await ReadUtf8Async(stream, timeout.Token).ConfigureAwait(false), year);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                lastError = new HttpRequestException("连接日历数据源超时，请稍后重试或手动导入。");
                continue;
            }
            catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException)
            {
                lastError = error;
                continue;
            }
            cancellationToken.ThrowIfCancellationRequested();
            var cached = new CachedHolidayYear(data, source, "联网更新", DateTimeOffset.UtcNow);
            await Task.Run(() => _store.Save(cached, cancellationToken), cancellationToken).ConfigureAwait(false);
            return LoadLocal();
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (notFoundCount == sources.Length)
            throw new InvalidDataException($"{year} 年日历尚未发布，或数据源暂未提供该年度数据；已有日历未更改。");
        if (lastError is InvalidDataException)
            throw new InvalidDataException($"{year} 年日历数据无效，已有日历未更改。" + lastError.Message, lastError);
        throw new HttpRequestException("无法获取节假日日历，请检查网络或手动导入；已有日历未更改。", lastError);
    }

    private static async Task<string> ReadUtf8Async(Stream input, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        byte[] buffer = new byte[8192];
        int read;
        while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) != 0)
        {
            if (output.Length + read > MaximumBytes) throw new InvalidDataException("日历文件不能超过 256 KiB。");
            output.Write(buffer, 0, read);
        }
        try { return StrictUtf8.GetString(output.GetBuffer(), 0, (int)output.Length).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException error) { throw new InvalidDataException("日历文件必须是有效的 UTF-8 JSON。", error); }
    }
}
