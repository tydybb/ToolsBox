using System.IO;
using ToolsBox.App.WorkCountdown;
using ToolsBox.Core.WorkCountdown;

namespace ToolsBox.App.Tests.WorkCountdown;

public sealed class ZeroOvertimeRecordTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(59, 59)]
    [InlineData(60, 0)]
    public void FinishOnlyAddsDatesWithAtLeastOneWholeNetHour(int minutes, int seconds)
    {
        DateTime now = new(2026, 11, 6, 9, 0, 0);
        using var vm = new WorkCountdownViewModel(() => now, new StateStore(), false)
        { StartTimeText = "09:00", DayMode = CountdownDayMode.Workday };
        vm.StartCommand.Execute(null);
        now = new DateTime(2026, 11, 6, 18, 0, 0).AddMinutes(minutes).AddSeconds(seconds);
        vm.FinishCommand.Execute(null);
        Assert.True(vm.IsFinished);
        if (minutes < 60)
        {
            Assert.Empty(vm.OvertimeRecords);
            Assert.False(vm.HasOvertimeRecords);
            Assert.True(vm.HasNoOvertimeRecords);
            Assert.Equal("已记录 0 天 · 加班合计 0小时", vm.OvertimeSummaryText);
        }
        else
        {
            Assert.Equal("1小时", Assert.Single(vm.OvertimeRecords).DurationText);
            Assert.Equal("已记录 1 天 · 加班合计 1小时", vm.OvertimeSummaryText);
        }
    }

    [Fact]
    public void OldZeroHourDatesAreHiddenWithoutRewritingPreciseHistory()
    {
        string directory = Path.Combine(Path.GetTempPath(), "ToolsBox-zero-overtime-" + Guid.NewGuid().ToString("N"));
        try
        {
            string path = Path.Combine(directory, "history.json");
            var history = new JsonOvertimeHistoryStore(path);
            foreach (int day in new[] { 1, 2, 3 })
            {
                DateTime start = new(2026, 11, day, 13, 0, 0);
                TimeSpan duration = day == 3 ? TimeSpan.FromMinutes(119) : TimeSpan.FromMinutes(59);
                history.Upsert(new(new(2026, 11, day), start, null, start + duration, duration.Ticks));
            }
            byte[] original = File.ReadAllBytes(path);
            using var vm = new WorkCountdownViewModel(() => new(2026, 11, 6, 9, 0, 0), new StateStore(), false, history);
            Assert.Equal("2026-11-03", Assert.Single(vm.OvertimeRecords).DateText);
            Assert.Equal("已记录 1 天 · 加班合计 1小时", vm.OvertimeSummaryText);
            vm.PreviousOvertimeMonthCommand.Execute(null);
            Assert.Empty(vm.OvertimeRecords);
            vm.NextOvertimeMonthCommand.Execute(null);
            vm.RefreshOvertimeHistoryCommand.Execute(null);
            Assert.Single(vm.OvertimeRecords);
            Assert.Equal(original, File.ReadAllBytes(path));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public void LaterZeroHourFinishRemovesOldVisibleRecordAndStaleRecoveryCannotBringItBack()
    {
        DateTime now = new(2026, 11, 6, 21, 0, 0);
        var history = new MemoryOvertimeHistoryStore();
        var state = new StateStore();
        using (var first = new WorkCountdownViewModel(() => now, state, false, history)
        { StartTimeText = "09:00", DayMode = CountdownDayMode.Workday })
        {
            first.StartCommand.Execute(null);
            first.FinishCommand.Execute(null);
            Assert.Single(first.OvertimeRecords);
        }
        var stale = state.State;
        now = new(2026, 11, 6, 22, 30, 0);
        using (var correction = new WorkCountdownViewModel(() => now, state, false, history)
        { StartTimeText = "22:00", DayMode = CountdownDayMode.Workday })
        {
            correction.StartCommand.Execute(null);
            correction.FinishCommand.Execute(null);
            Assert.Empty(correction.OvertimeRecords);
        }
        using var recovered = new WorkCountdownViewModel(() => now.AddDays(1), new StateStore { State = stale }, false, history);
        Assert.Empty(recovered.OvertimeRecords);
        Assert.Equal(now, Assert.Single(history.Load()).FinishedAt);
    }

    private sealed class StateStore : ICountdownStateStore
    {
        public CountdownState? State;
        public CountdownState? Load() => State;
        public void Save(CountdownState state) => State = state;
        public void Clear() => State = null;
    }
}
