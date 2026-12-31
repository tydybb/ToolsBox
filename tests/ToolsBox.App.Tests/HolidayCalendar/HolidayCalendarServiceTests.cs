using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using ToolsBox.App.HolidayCalendar;
using ToolsBox.Core.WorkCountdown;

namespace ToolsBox.App.Tests.HolidayCalendar;

public sealed class HolidayCalendarServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ToolsBox-calendar-" + Guid.NewGuid().ToString("N"));
    private string Cache => Path.Combine(_root, "cache");

    [Fact]
    public void EmptyCacheUsesEmbeddedCalendarWithoutNetworking()
    {
        var calls = 0;
        using var client = Client((_, _) => { calls++; throw new InvalidOperationException(); });
        var service = new HolidayCalendarService(new HolidayCalendarStore(Cache), client);
        var status = service.LoadLocal();
        Assert.Equal(new[] { 2026 }, status.Calendar.SupportedYears);
        Assert.Equal("内置", Assert.Single(status.Entries).SourceKind);
        Assert.Empty(status.Warnings);
        Assert.Equal(DayKind.Workday, status.Calendar.GetDay(new DateOnly(2026, 10, 10)).Kind);
        Assert.Equal(0, calls);
        Assert.False(Directory.Exists(Cache));
    }

    [Fact]
    public async Task NetworkUpdateIsStoredWithSourceAndSurvivesNewServiceInstance()
    {
        var requested = new List<Uri>();
        using var client = Client((request, _) => { requested.Add(request.RequestUri!); return Task.FromResult(Json(Year(2027))); });
        var first = new HolidayCalendarService(new HolidayCalendarStore(Cache), client);
        var updated = await first.UpdateYearAsync(2027);
        var restored = new HolidayCalendarService(new HolidayCalendarStore(Cache), client).LoadLocal();
        Assert.Equal(new[] { 2026, 2027 }, restored.Calendar.SupportedYears);
        var entry = Assert.Single(updated.Entries, entry => entry.Year == 2027);
        Assert.Equal("联网更新", entry.SourceKind);
        Assert.Contains("raw.githubusercontent.com", entry.Source);
        Assert.NotNull(entry.UpdatedAt);
        Assert.Single(requested);
        Assert.Equal("https", requested[0].Scheme);
        Assert.Equal("/NateScarlet/holiday-cn/master/2027.json", requested[0].AbsolutePath);
        Assert.Equal(DayKind.RestDay, restored.Calendar.GetDay(new DateOnly(2027, 1, 1)).Kind);
        Assert.Empty(restored.Warnings);
        Assert.Single(Directory.GetFiles(Cache));
    }

    [Fact]
    public async Task ImportAddsYearAndReplacesOnlyItsOwnYear()
    {
        var service = new HolidayCalendarService(new HolidayCalendarStore(Cache));
        await service.ImportAsync(await Input("2027.json", Year(2027)));
        await service.ImportAsync(await Input("2028.json", Year(2028)));
        var result = await service.ImportAsync(await Input("updated.json", Year(2027, "2027-01-02")));
        Assert.Equal(new[] { 2026, 2027, 2028 }, result.Calendar.SupportedYears);
        Assert.Equal("手动导入", Assert.Single(result.Entries, x => x.Year == 2027).SourceKind);
        Assert.Equal("updated.json", Assert.Single(result.Entries, x => x.Year == 2027).Source);
        Assert.Equal(DayKind.Workday, result.Calendar.GetDay(new DateOnly(2027, 1, 1)).Kind);
        Assert.Equal(DayKind.RestDay, result.Calendar.GetDay(new DateOnly(2027, 1, 2)).Kind);
        Assert.Equal(2, Directory.GetFiles(Cache).Length);
    }

    [Fact]
    public async Task SeparateInstancesSeeImportsOnNextLocalLoadAndApplyOnlyChangedData()
    {
        var applied = new List<WorkCalendarSnapshot>();
        var observer = new HolidayCalendarService(new HolidayCalendarStore(Cache), apply: applied.Add);
        observer.LoadLocal(); observer.LoadLocal();
        Assert.Single(applied);
        var writer = new HolidayCalendarService(new HolidayCalendarStore(Cache));
        await writer.ImportAsync(await Input("2027.json", Year(2027)));
        var refreshed = observer.LoadLocal(); observer.LoadLocal();
        Assert.Equal(2, applied.Count);
        Assert.Contains(2027, refreshed.Calendar.SupportedYears);
        Assert.Equal(DayKind.RestDay, applied[^1].GetDay(new DateOnly(2027, 1, 1)).Kind);
    }

    [Fact]
    public async Task NetworkFailureOrInvalidImportLeavesPreviousFileByteForByteIntact()
    {
        using var client = Client((_, _) => throw new HttpRequestException("simulated offline"));
        var service = new HolidayCalendarService(new HolidayCalendarStore(Cache), client);
        await service.ImportAsync(await Input("2027.json", Year(2027)));
        byte[] before = File.ReadAllBytes(Path.Combine(Cache, "2027.json"));
        await Assert.ThrowsAsync<HttpRequestException>(() => service.UpdateYearAsync(2027));
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ImportAsync(InputSync("bad.json", "<html>not JSON</html>")));
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(Cache, "2027.json")));
        Assert.Contains(2027, service.LoadLocal().Calendar.SupportedYears);
        Assert.Single(Directory.GetFiles(Cache));
    }

    [Theory]
    [InlineData("wrong-year")]
    [InlineData("oversized")]
    [InlineData("html")]
    [InlineData("empty")]
    public async Task UnusableNetworkPayloadNeverOverwritesGoodCache(string mode)
    {
        using var client = Client((_, _) => Task.FromResult(Json(mode switch
        {
            "wrong-year" => Year(2028), "oversized" => new string(' ', 262145),
            "html" => "<html>proxy error</html>", _ => ""
        })));
        var service = new HolidayCalendarService(new HolidayCalendarStore(Cache), client);
        await service.ImportAsync(await Input("2027.json", Year(2027)));
        byte[] before = File.ReadAllBytes(Path.Combine(Cache, "2027.json"));
        await Assert.ThrowsAsync<InvalidDataException>(() => service.UpdateYearAsync(2027));
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(Cache, "2027.json")));
    }

    [Fact]
    public async Task FailedPrimarySourceUsesOnlyFixedHttpsFallback()
    {
        var requests = new List<Uri>();
        using var client = Client((request, _) =>
        {
            requests.Add(request.RequestUri!);
            return Task.FromResult(requests.Count == 1 ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : Json(Year(2027)));
        });
        var result = await new HolidayCalendarService(new HolidayCalendarStore(Cache), client).UpdateYearAsync(2027);
        Assert.Equal(2, requests.Count);
        Assert.Equal("cdn.jsdelivr.net", requests[1].Host);
        Assert.Equal("https", requests[1].Scheme);
        Assert.Contains("cdn.jsdelivr.net", Assert.Single(result.Entries, x => x.Year == 2027).Source);
    }

    [Fact]
    public async Task TimedOutSourceCanUseFallbackWhileUserCancellationCannot()
    {
        int requests = 0;
        using var client = Client((_, _) =>
        {
            requests++;
            if (requests == 1) throw new TaskCanceledException("synthetic request timeout");
            return Task.FromResult(Json(Year(2027)));
        });
        var result = await new HolidayCalendarService(new HolidayCalendarStore(Cache), client).UpdateYearAsync(2027);
        Assert.Equal(2, requests);
        Assert.Contains(2027, result.Calendar.SupportedYears);
    }

    [Fact]
    public async Task UnpublishedYearReportsMissingDataWithoutCreatingCache()
    {
        using var client = Client((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));
        var service = new HolidayCalendarService(new HolidayCalendarStore(Cache), client);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => service.UpdateYearAsync(2029));
        Assert.Contains("2029", error.Message);
        Assert.Contains("尚未发布", error.Message);
        Assert.False(Directory.Exists(Cache));
    }

    [Fact]
    public async Task CancellationDoesNotTryFallbackOrReplaceFile()
    {
        using var canceled = new CancellationTokenSource();
        var requests = 0;
        using var client = Client((_, token) =>
        {
            requests++; canceled.Cancel(); token.ThrowIfCancellationRequested(); throw new InvalidOperationException();
        });
        var service = new HolidayCalendarService(new HolidayCalendarStore(Cache), client);
        await service.ImportAsync(await Input("2027.json", Year(2027)));
        byte[] before = File.ReadAllBytes(Path.Combine(Cache, "2027.json"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.UpdateYearAsync(2027, canceled.Token));
        Assert.Equal(1, requests);
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(Cache, "2027.json")));
    }

    [Fact]
    public async Task CorruptCacheFallsBackToEmbeddedAndKeepsOtherYearsAndOriginalFile()
    {
        var service = new HolidayCalendarService(new HolidayCalendarStore(Cache));
        await service.ImportAsync(await Input("2027.json", Year(2027)));
        const string bad = "{ broken cache";
        File.WriteAllText(Path.Combine(Cache, "2026.json"), bad);
        var result = service.LoadLocal();
        Assert.Equal(new[] { 2026, 2027 }, result.Calendar.SupportedYears);
        Assert.Equal("内置", Assert.Single(result.Entries, x => x.Year == 2026).SourceKind);
        Assert.Contains(result.Warnings, warning => warning.Contains("2026"));
        Assert.Equal(bad, File.ReadAllText(Path.Combine(Cache, "2026.json")));
    }

    [Fact]
    public async Task CacheFileNameMustMatchItsDeclaredYear()
    {
        var service = new HolidayCalendarService(new HolidayCalendarStore(Cache));
        await service.ImportAsync(await Input("2027.json", Year(2027)));
        File.Move(Path.Combine(Cache, "2027.json"), Path.Combine(Cache, "2028.json"));
        var result = new HolidayCalendarService(new HolidayCalendarStore(Cache)).LoadLocal();
        Assert.Equal(new[] { 2026 }, result.Calendar.SupportedYears);
        Assert.Single(result.Warnings);
        Assert.True(File.Exists(Path.Combine(Cache, "2028.json")));
    }

    [Fact]
    public async Task OversizedImportDoesNotCreateCache()
    {
        var service = new HolidayCalendarService(new HolidayCalendarStore(Cache));
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ImportAsync(InputSync("large.json", new string(' ', 262145))));
        Assert.False(Directory.Exists(Cache));
    }

    [Fact]
    public async Task DamagedPreviouslyLoadedYearKeepsLastGoodUntilAValidReplacementArrives()
    {
        var service = new HolidayCalendarService(new HolidayCalendarStore(Cache));
        var good = await service.ImportAsync(await Input("2027.json", Year(2027)));
        File.WriteAllText(Path.Combine(Cache, "2027.json"), "{corrupt");

        var retained = service.LoadLocal();
        var fresh = new HolidayCalendarService(new HolidayCalendarStore(Cache)).LoadLocal();

        Assert.Same(good.Calendar, retained.Calendar);
        Assert.Contains(2027, retained.Calendar.SupportedYears);
        Assert.Contains(retained.Warnings, x => x.Contains("2027"));
        Assert.DoesNotContain(2027, fresh.Calendar.SupportedYears);
        Assert.Equal("{corrupt", File.ReadAllText(Path.Combine(Cache, "2027.json")));

        await new HolidayCalendarService(new HolidayCalendarStore(Cache)).ImportAsync(await Input("fixed.json", Year(2027, "2027-01-02")));
        var recovered = service.LoadLocal();
        Assert.Empty(recovered.Warnings);
        Assert.NotSame(good.Calendar, recovered.Calendar);
        Assert.Equal(DayKind.Workday, recovered.Calendar.GetDay(new DateOnly(2027, 1, 1)).Kind);
    }

    [Fact]
    public async Task ServiceWithoutApplyCallbackNeverModifiesGlobalCalendar()
    {
        var original = ChinaWorkCalendar.Current;
        var service = new HolidayCalendarService(new HolidayCalendarStore(Cache));
        await service.ImportAsync(await Input("2027.json", Year(2027)));
        Assert.Same(original, ChinaWorkCalendar.Current);
    }

    [Fact]
    public async Task StreamWithoutContentLengthIsBoundedBeforeCacheWrite()
    {
        using var client = Client((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new NonSeekableReadStream(Encoding.UTF8.GetBytes(new string(' ', 262145))))
        }));
        var service = new HolidayCalendarService(new HolidayCalendarStore(Cache), client);

        await Assert.ThrowsAsync<InvalidDataException>(() => service.UpdateYearAsync(2027));

        Assert.False(Directory.Exists(Cache));
    }

    [Fact]
    public async Task TemporarilyLockedCacheKeepsItsLastValidYearAndRecovers()
    {
        var service = new HolidayCalendarService(new HolidayCalendarStore(Cache));
        var original = await service.ImportAsync(await Input("2027.json", Year(2027)));
        using (var held = new FileStream(Path.Combine(Cache, "2027.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var unavailable = service.LoadLocal();
            Assert.Same(original.Calendar, unavailable.Calendar);
            Assert.Contains(2027, unavailable.Calendar.SupportedYears);
            Assert.NotEmpty(unavailable.Warnings);
        }
        var recovered = service.LoadLocal();
        Assert.Same(original.Calendar, recovered.Calendar);
        Assert.Empty(recovered.Warnings);
    }

    [Fact]
    public async Task ImportNeverFollowsSourceUrlsOrExecutesSchemaMetadata()
    {
        int networkCalls = 0;
        using var client = Client((_, _) => { networkCalls++; throw new InvalidOperationException(); });
        var service = new HolidayCalendarService(new HolidayCalendarStore(Cache), client);
        string json = Year(2027).Replace("https://www.gov.cn/example", "https://127.0.0.1/private")
            .Insert(1, "\"$schema\":\"https://127.0.0.1/schema\",");
        await service.ImportAsync(await Input("2027.json", json));

        Assert.Equal(0, networkCalls);
    }

    [Fact]
    public void ApplyCallbackCanReloadCommittedStateWithoutRecursivePublication()
    {
        HolidayCalendarService? service = null;
        int callbacks = 0;
        service = new HolidayCalendarService(new HolidayCalendarStore(Cache), apply: calendar =>
        {
            callbacks++;
            if (callbacks > 1) throw new InvalidOperationException("synthetic repeated calendar publication");
            Assert.Same(calendar, service!.LoadLocal().Calendar);
        });

        var loaded = service.LoadLocal();

        Assert.Equal(1, callbacks);
        Assert.Equal(new[] { 2026 }, loaded.Calendar.SupportedYears);
    }

    private static string Year(int year, string? offDate = null) =>
        $$"""{"year":{{year}},"papers":["https://www.gov.cn/example"],"days":[{"name":"元旦","date":"{{offDate ?? $"{year}-01-01"}}","isOffDay":true}]}""";

    private async Task<string> Input(string name, string json)
    {
        Directory.CreateDirectory(_root);
        string path = Path.Combine(_root, name);
        await File.WriteAllTextAsync(path, json);
        return path;
    }

    private string InputSync(string name, string json)
    {
        Directory.CreateDirectory(_root);
        string path = Path.Combine(_root, name);
        File.WriteAllText(path, json);
        return path;
    }

    private static HttpResponseMessage Json(string content) => new(HttpStatusCode.OK) { Content = new StringContent(content, Encoding.UTF8, "application/json") };
    private static HttpClient Client(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> response) => new(new Handler(response));
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => response(request, cancellationToken);
    }
    private sealed class NonSeekableReadStream(byte[] data) : Stream
    {
        private readonly MemoryStream _inner = new(data);
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => _inner.ReadAsync(buffer, cancellationToken);
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) _inner.Dispose(); base.Dispose(disposing); }
    }
    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }
}
