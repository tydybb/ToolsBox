using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ToolsBox.App.Attendance;
using ToolsBox.App.WorkCountdown;
using ToolsBox.Core.Attendance;
using ToolsBox.Core.WorkCountdown;

namespace ToolsBox.App.Tests.Attendance;

public sealed class DingTalkCliTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ToolsBox-punches-" + Guid.NewGuid().ToString("N"));
    private readonly DateTime _day = new(2026, 9, 22);

    [Fact]
    public Task AuthorizationButtonRequestsOneInteractiveLoginFromTheOrdinaryHost() => WpfTestThread.RunAsync(async () =>
    {
        var store = new AttendanceStore(_root);
        store.Update(o => o with { Enabled = true, AccountDirectory = "local" });
        int launches = 0;
        var panel = new AttendancePanel(store, _ => { }, () => launches++, () => true);
        panel.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        var authorize = Assert.IsType<Button>(panel.FindName("AuthorizeDingTalk"));
        authorize.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var options = store.LoadOptions();
        Assert.True(options.PreferDingTalk);
        Assert.NotNull(options.CheckRequestedAt);
        Assert.Equal("local", options.AccountDirectory);
        Assert.Equal(1, launches);
        Assert.Contains("浏览器", ((TextBlock)panel.FindName("AttendanceStatus")).Text);
        Assert.False(authorize.IsEnabled);
        var calls = new List<bool>();
        var now = DateTime.Now;
        var coordinator = new AttendanceCoordinator(store, (_, _) => throw new InvalidOperationException(), () => now,
            (_, _, login) =>
            {
                calls.Add(login);
                return Task.FromResult(new DingTalkReadResult(new("org:me", now, null, null, null)));
            });
        await coordinator.CheckAsync(true);
        Assert.Equal("org:me", store.LoadOptions().DingTalkProfile);
        Assert.Equal(options.CheckRequestedAt, store.LoadSnapshot()!.CompletedRequest);
        store.Update(o => o with { CheckRequestedAt = now.AddMilliseconds(1) });
        await coordinator.CheckAsync(true);
        Assert.Equal(new[] { true, false }, calls);
        panel.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
    });

    [Fact]
    public void SelectsLatestValidPunchPerWorkdayAndAccountRegardlessOfOrder()
    {
        long Unix(DateTime at) => new DateTimeOffset(at).ToUnixTimeMilliseconds();
        object Punch(string type, DateTime time, string valid = "Y", string user = "me", int day = 0) =>
            new { corpId = "org", userId = user, checkType = type, isLegal = valid,
                userCheckTime = Unix(time), workDate = Unix(_day.AddDays(day)) };
        var rows = new object[]
        {
            Punch("OffDuty", _day.AddHours(19)), Punch("OffDuty", _day.AddHours(17)),
            Punch("OnDuty", _day.AddHours(8)), Punch("OnDuty", _day.AddHours(7.75)),
            Punch("OffDuty", _day.AddHours(20), "N"), Punch("OffDuty", _day.AddHours(23)),
            Punch("OffDuty", _day.AddHours(21), user:"other"), new { userCheckTime = Unix(_day.AddHours(21)) },
            Punch("OnDuty", _day.AddHours(-16), day:-1), Punch("OffDuty", _day.AddHours(-6), day:-1),
            Punch("OffDuty", _day.AddHours(-5), day:-1)
        };
        var response = JsonSerializer.SerializeToElement(new { ok = true, data = new { complete = true, records = rows } });
        var result = DingTalkCli.ReadPunches(response, "org:me", _day.AddHours(22));
        Assert.Equal(new DingTalkPunches("org:me", _day.AddHours(8), _day.AddHours(19),
            _day.AddHours(-16), _day.AddHours(-5)), result);
        var partial = JsonSerializer.SerializeToElement(new { ok = true, data = new { complete = false, records = rows } });
        Assert.Null(DingTalkCli.ReadPunches(partial, "org:me", _day.AddHours(22)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnavailableOrDisabledOnlineReaderUsesExistingLocalAccount(bool prefer)
    {
        var store = new AttendanceStore(_root);
        var now = _day.AddHours(9);
        store.Update(o => o with { Enabled = true, PreferDingTalk = prefer, AccountDirectory = "local" });
        int online = 0, local = 0;
        var coordinator = new AttendanceCoordinator(store, (o, _) =>
        {
            local++;
            Assert.Equal("local", o.AccountDirectory);
            return Task.FromResult(new AttendanceStatus(true, true, "08:35", null, 1, null));
        }, () => now, (_, _, login) =>
        {
            Assert.False(login);
            online++;
            return Task.FromResult(new DingTalkReadResult(null, "钉钉返回的数据无法解析。"));
        });
        await coordinator.CheckAsync(true);
        Assert.Equal(prefer ? 1 : 0, online);
        Assert.Equal(1, local);
        var snapshot = store.LoadSnapshot()!;
        Assert.Equal(_day.AddHours(8).AddMinutes(35), snapshot.ClockInAt);
        Assert.Null(snapshot.Punches);
        Assert.Contains("本地", snapshot.Message);
        Assert.DoesNotContain("未授权或暂不可用", snapshot.Message);
        if (prefer) Assert.Contains("无法解析", snapshot.Message);
    }

    [Fact]
    public async Task AfternoonRefreshUsesLatestValidEndAndOnlyNotifiesOnce()
    {
        var store = new AttendanceStore(_root);
        var now = _day.AddHours(9);
        store.Update(o => o with { Enabled = true, PreferDingTalk = true });
        var data = new DingTalkPunches("org:me", _day.AddHours(8).AddSeconds(12), null,
            _day.AddHours(-16), _day.AddHours(-5));
        var coordinator = new AttendanceCoordinator(store, (_, _) => throw new InvalidOperationException(), () => now,
            (profile, _, _) => Task.FromResult(new DingTalkReadResult(data)));
        var history = new MemoryOvertimeHistoryStore();
        using var vm = new WorkCountdownViewModel(() => now, new Memory(), false, history);
        using var bridge = new AttendanceCountdownBridge(store, vm, _ => true, false, () => now, () => true);
        int notifications = 0;
        vm.WorkFinished += (_, _) => notifications++;
        await coordinator.CheckAsync(true);
        bridge.Tick();
        Assert.Equal("org:me", store.LoadOptions().DingTalkProfile);
        Assert.Equal(_day.AddHours(8), vm.Schedule!.Start);
        Assert.Equal(_day.AddHours(-5), Assert.Single(history.Load()).FinishedAt);

        now = _day.AddHours(18);
        data = data with { ClockOutAt = now.AddMinutes(-10) };
        await coordinator.CheckAsync(true);
        bridge.Tick();
        Assert.False(vm.IsFinished);
        vm.FinishCommand.Execute(null);
        Assert.Equal(data.ClockOutAt, vm.FinishedAt);
        Assert.Equal(now, store.LoadOptions().CheckRequestedAt);

        now = _day.AddHours(20);
        data = data with { ClockOutAt = _day.AddHours(19).AddMinutes(35).AddSeconds(10) };
        await coordinator.CheckAsync(true);
        bridge.Tick();
        Assert.Equal(data.ClockOutAt, vm.FinishedAt);
        Assert.Equal(1, notifications);
        var today = history.Load().Single(r => r.WorkDate == DateOnly.FromDateTime(_day));
        Assert.Equal(data.ClockOutAt, today.FinishedAt);
        Assert.Equal(data.ClockInAt, today.StartedAt);
        Assert.Equal(new TimeSpan(2, 5, 10), today.Duration);
    }

    [Fact]
    public void ADelayedPunchCanCorrectTheClickTimeWithoutChangingManualHistory()
    {
        var now = _day.AddHours(18);
        var store = new AttendanceStore(_root);
        store.Update(o => o with { Enabled = true, PreferDingTalk = true, DingTalkProfile = "org:me" });
        var history = new MemoryOvertimeHistoryStore();
        var previous = _day.AddDays(-1);
        var manual = new OvertimeRecord(DateOnly.FromDateTime(previous), previous, null, previous.AddHours(3),
            TimeSpan.FromHours(3).Ticks, true);
        history.Upsert(manual);
        var data = new DingTalkPunches("org:me", _day.AddHours(8), null, previous.AddHours(8), previous.AddHours(19));
        store.SaveSnapshot(new(now, data.ClockInAt, "", "", Punches:data));
        using var vm = new WorkCountdownViewModel(() => now, new Memory(), false, history);
        using var bridge = new AttendanceCountdownBridge(store, vm, _ => true, false, () => now, () => true);
        bridge.Tick();
        Assert.Equal(manual, Assert.Single(history.Load()));
        vm.FinishCommand.Execute(null);
        Assert.Equal(now, vm.FinishedAt);
        var end = now.AddMinutes(-2);
        now = now.AddMinutes(1);
        store.SaveSnapshot(new(now, data.ClockInAt, "", "", Punches:data with { ClockOutAt = end }));
        bridge.Tick();
        Assert.Equal(end, vm.FinishedAt);
        Assert.Equal(end, history.Load().Single(r => r.WorkDate == DateOnly.FromDateTime(_day)).FinishedAt);
        Assert.Contains(manual, history.Load());
    }

    [Fact]
    public async Task LosingAuthorizationClearsTheOnlineEndAndKeepsLocalFinish()
    {
        var now = _day.AddHours(19);
        var store = new AttendanceStore(_root);
        store.Update(o => o with { Enabled = true, PreferDingTalk = true });
        DingTalkPunches? online = new("org:me", _day.AddHours(8), _day.AddHours(18), null, null);
        var coordinator = new AttendanceCoordinator(store,
            (_, _) => Task.FromResult(new AttendanceStatus(true, true, "08:00", null, 1, null)),
            () => now, (_, _, _) => Task.FromResult(new DingTalkReadResult(online, online is null ? "授权已过期。" : null)));
        using var vm = new WorkCountdownViewModel(() => now, new Memory(), false);
        using var bridge = new AttendanceCountdownBridge(store, vm, _ => true, false, () => now, () => true);
        await coordinator.CheckAsync(true);
        bridge.Tick();
        online = null;
        store.Update(o => o with { CheckRequestedAt = now });
        await coordinator.CheckAsync(true);
        bridge.Tick();
        Assert.Contains("已读取本地上班打卡", store.LoadSnapshot()!.Message);
        vm.FinishCommand.Execute(null);
        Assert.Equal(now, vm.FinishedAt);
    }

    [Fact]
    public Task PanelEnablesAndDisablesOnlineReadingWithoutChangingLocalDirectory() => WpfTestThread.RunAsync(() =>
    {
        var store = new AttendanceStore(_root);
        store.Update(o => o with { Enabled = true, AccountDirectory = _root });
        var panel = new AttendancePanel(store, _ => { }, () => { }, () => true);
        panel.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        var check = (CheckBox)panel.FindName("PreferDingTalk");
        var details = (StackPanel)panel.FindName("AttendanceDetails");
        var save = details.Children.OfType<WrapPanel>().Single().Children.OfType<Button>().Single(b => Equals(b.Content, "保存设置"));
        Assert.False(check.IsChecked);
        check.IsChecked = true;
        save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.True(store.LoadOptions().PreferDingTalk);
        Assert.NotNull(store.LoadOptions().CheckRequestedAt);
        store.Update(o => o with { DingTalkProfile = "org:me" });
        check.IsChecked = false;
        save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.False(store.LoadOptions().PreferDingTalk);
        Assert.Null(store.LoadOptions().DingTalkProfile);
        Assert.Equal(_root, store.LoadOptions().AccountDirectory);
        panel.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        return Task.CompletedTask;
    });

    private sealed class Memory : ICountdownStateStore
    {
        public CountdownState? Load() => null;
        public void Save(CountdownState state) { }
        public void Clear() { }
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }
}
