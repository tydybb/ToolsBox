using System.Text.Json;
using ToolsBox.App.Attendance;
using ToolsBox.App.WorkCountdown;
using ToolsBox.Core.WorkCountdown;

namespace ToolsBox.App.Tests.HolidayCalendar;

public sealed class HolidayCalendarIntegrationTests
{
    [Fact]
    public Task CalendarChangeDoesNotReclassifyRunningOrRestoredTaskButExplicitStartUsesNewData() => WpfTestThread.RunAsync(() =>
    {
        WorkCalendarSnapshot original = ChinaWorkCalendar.Current;
        var store = new StateStore();
        try
        {
            ChinaWorkCalendar.Apply(WorkCalendarSnapshot.BuiltIn);
            DateTime now = new(2026, 11, 5, 10, 0, 0);
            using var vm = new WorkCountdownViewModel(() => now, store, false) { StartTimeText = "08:30", OvertimeText = "4" };
            vm.StartCommand.Execute(null);
            var schedule = Assert.IsType<WorkSchedule>(vm.Schedule);
            Assert.NotNull(schedule.NormalEnd);
            Assert.Contains("AppliedKind", JsonSerializer.Serialize(store.State));
            ChinaWorkCalendar.Apply(Changed2026());
            vm.Refresh();
            Assert.Same(schedule, vm.Schedule);
            Assert.Contains("正常出勤", vm.AttendanceText);
            Assert.Contains("假期上班", vm.Card.FactText);
            using var restored = new WorkCountdownViewModel(() => now, store, false);
            Assert.Equal(schedule, restored.Schedule);
            Assert.Contains("正常出勤", restored.AttendanceText);
            restored.StartCommand.Execute(null);
            Assert.Null(restored.Schedule!.NormalEnd);
            Assert.Equal("", restored.ErrorMessage);
        }
        finally { ChinaWorkCalendar.Apply(original); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task FinishingAfterDataChangePreservesActualWorkdayOvertimeAndDailyWholeHours() => WpfTestThread.RunAsync(() =>
    {
        var original = ChinaWorkCalendar.Current;
        try
        {
            ChinaWorkCalendar.Apply(WorkCalendarSnapshot.BuiltIn);
            DateTime now = new(2026, 11, 5, 8, 30, 0);
            var history = new MemoryOvertimeHistoryStore();
            using var vm = new WorkCountdownViewModel(() => now, new StateStore(), false, history) { StartTimeText = "08:30", OvertimeText = "2" };
            vm.StartCommand.Execute(null);
            ChinaWorkCalendar.Apply(Changed2026());
            now = new(2026, 11, 5, 20, 29, 0);
            vm.FinishCommand.Execute(null);
            var row = Assert.Single(vm.OvertimeRecords);
            Assert.Equal(new DateTime(2026, 11, 5, 17, 30, 0), row.Record.NormalEnd);
            Assert.Equal(TimeSpan.FromMinutes(149).Ticks, row.Record.OvertimeTicks);
            Assert.Equal("2小时", row.DurationText);
            Assert.Contains("2小时", vm.OvertimeSummaryText);
        }
        finally { ChinaWorkCalendar.Apply(original); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task ImportedYearIsUsedByCountdownHolidayCopyAndAttendanceWithTodayOverrideStillFirst() => WpfTestThread.RunAsync(() =>
    {
        var original = ChinaWorkCalendar.Current;
        try
        {
            ChinaWorkCalendar.Apply(WorkCalendarSnapshot.Create([HolidayYearData.Parse("""
                {"year":2027,"papers":["https://www.gov.cn/synthetic-test"],"days":[
                  {"name":"元旦","date":"2027-01-01","isOffDay":true},
                  {"name":"元旦","date":"2027-01-02","isOffDay":false}]}
                """)]));
            using var vm = new WorkCountdownViewModel(() => new(2027, 1, 1, 10, 0, 0), new StateStore(), false)
            { StartTimeText = "08:30", OvertimeText = "4" };
            vm.StartCommand.Execute(null);
            Assert.Equal("", vm.ErrorMessage);
            Assert.Null(vm.Schedule!.NormalEnd);
            Assert.Contains("元旦", vm.Card.FactText);
            Assert.DoesNotContain("2026", vm.DayChoices[0].Label);
            var options = new AttendanceOptions();
            Assert.False(options.IsWorkday(new(2027, 1, 1)));
            Assert.True(options.IsWorkday(new(2027, 1, 2)));
            Assert.True((options with { OverrideDate = new(2027, 1, 1), OverrideWorkday = true }).IsWorkday(new(2027, 1, 1)));
            Assert.False((options with { OverrideDate = new(2027, 1, 2), OverrideWorkday = false }).IsWorkday(new(2027, 1, 2)));
            Assert.False(options.IsWorkday(new(2028, 1, 3)));
        }
        finally { ChinaWorkCalendar.Apply(original); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task LegacyStateWithoutAppliedKindStillRestoresAndUnknownYearGivesImportHint() => WpfTestThread.RunAsync(() =>
    {
        var original = ChinaWorkCalendar.Current;
        try
        {
            ChinaWorkCalendar.Apply(WorkCalendarSnapshot.BuiltIn);
            var state = JsonSerializer.Deserialize<CountdownState>("""
                {"WorkDate":"2026-11-05","StartTime":"08:30","Mode":0,"OvertimeHours":0}
                """);
            using var legacy = new WorkCountdownViewModel(() => new(2026, 11, 5, 10, 0, 0), new StateStore { State = state }, false);
            Assert.NotNull(legacy.Schedule);
            using var future = new WorkCountdownViewModel(() => new(2028, 1, 3, 10, 0, 0), new StateStore(), false);
            future.StartCommand.Execute(null);
            Assert.Null(future.Schedule);
            Assert.Contains("导入", future.ErrorMessage);
            Assert.DoesNotContain("仅支持 2026", future.ErrorMessage);
        }
        finally { ChinaWorkCalendar.Apply(original); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task FirstRestoreMigratesLegacyAppliedKindBeforeLaterCalendarUpdates() => WpfTestThread.RunAsync(() =>
    {
        var original = ChinaWorkCalendar.Current;
        var store = new StateStore { State = new(new(2026, 11, 5), "08:30", CountdownDayMode.Automatic, 4) };
        try
        {
            ChinaWorkCalendar.Apply(WorkCalendarSnapshot.BuiltIn);
            using (var first = new WorkCountdownViewModel(() => new(2026, 11, 5, 10, 0, 0), store, false))
            {
                Assert.NotNull(first.Schedule!.NormalEnd);
                Assert.Equal(DayKind.Workday, store.State!.AppliedKind);
            }
            ChinaWorkCalendar.Apply(Changed2026());
            using var reopened = new WorkCountdownViewModel(() => new(2026, 11, 5, 10, 0, 0), store, false);
            Assert.Equal(new DateTime(2026, 11, 5, 17, 30, 0), reopened.Schedule!.NormalEnd);
        }
        finally { ChinaWorkCalendar.Apply(original); }
        return Task.CompletedTask;
    });

    private static WorkCalendarSnapshot Changed2026() => WorkCalendarSnapshot.Create([HolidayYearData.Parse("""
        {"year":2026,"papers":["https://www.gov.cn/synthetic-test"],"days":[{"name":"测试假期","date":"2026-11-05","isOffDay":true}]}
        """)]);

    private sealed class StateStore : ICountdownStateStore
    {
        public CountdownState? State;
        public CountdownState? Load() => State;
        public void Save(CountdownState state) => State = state;
        public void Clear() => State = null;
    }
}
