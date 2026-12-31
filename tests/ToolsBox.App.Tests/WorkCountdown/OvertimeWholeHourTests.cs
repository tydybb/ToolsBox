using System.IO;
using ToolsBox.App.WorkCountdown;
using ToolsBox.Core.WorkCountdown;

namespace ToolsBox.App.Tests.WorkCountdown;

public sealed class OvertimeWholeHourTests
{
    [Theory]
    [InlineData(0, 0, 0, "0小时")]
    [InlineData(0, 1, 0, "0小时")]
    [InlineData(0, 59, 59, "0小时")]
    [InlineData(1, 0, 0, "1小时")]
    [InlineData(1, 59, 59, "1小时")]
    [InlineData(2, 59, 59, "2小时")]
    public void DailyDisplayOnlyCountsCompleteHours(int hours, int minutes, int seconds, string expected)
    {
        var record = Record(1, new TimeSpan(hours, minutes, seconds));
        record.Validate();
        Assert.Equal(expected, new OvertimeRecordRow(record).DurationText);
        Assert.Equal(new TimeSpan(hours, minutes, seconds).Ticks, record.OvertimeTicks);
    }

    [Theory]
    [InlineData(59, 59, 0)]
    [InlineData(119, 119, 2)]
    [InlineData(179, 61, 3)]
    public void MonthlyTotalNeverAccumulatesDiscardedDailyMinutes(int firstMinutes, int secondMinutes, int hours)
    {
        var history = new MemoryOvertimeHistoryStore();
        history.Upsert(Record(1, TimeSpan.FromMinutes(firstMinutes)));
        history.Upsert(Record(2, TimeSpan.FromMinutes(secondMinutes)));
        using var vm = new WorkCountdownViewModel(() => new(2026, 11, 3, 9, 0, 0), new StateStore(), false, history);
        int days = (firstMinutes >= 60 ? 1 : 0) + (secondMinutes >= 60 ? 1 : 0);
        Assert.Equal(days, vm.OvertimeRecords.Count);
        Assert.Equal($"已记录 {days} 天 · 加班合计 {hours}小时", vm.OvertimeSummaryText);
        Assert.Equal(TimeSpan.FromMinutes(firstMinutes + secondMinutes).Ticks, history.Load().Sum(record => record.OvertimeTicks));
    }

    [Fact]
    public void ExistingJsonUsesWholeHoursWithoutRewritingPreciseHistory()
    {
        string root = Path.Combine(Path.GetTempPath(), "ToolsBox-overtime-whole-hours-" + Guid.NewGuid().ToString("N"));
        try
        {
            string path = Path.Combine(root, "overtime-history.json");
            var history = new JsonOvertimeHistoryStore(path);
            var original = Record(1, new TimeSpan(2, 59, 59));
            history.Upsert(original);
            byte[] originalBytes = File.ReadAllBytes(path);
            using var vm = new WorkCountdownViewModel(() => new(2026, 11, 3, 9, 0, 0), new StateStore(), false, history);
            Assert.Equal("2小时", Assert.Single(vm.OvertimeRecords).DurationText);
            Assert.Equal("已记录 1 天 · 加班合计 2小时", vm.OvertimeSummaryText);
            vm.PreviousOvertimeMonthCommand.Execute(null);
            Assert.Empty(vm.OvertimeRecords);
            vm.NextOvertimeMonthCommand.Execute(null);
            vm.RefreshOvertimeHistoryCommand.Execute(null);
            Assert.Equal("2小时", Assert.Single(vm.OvertimeRecords).DurationText);
            Assert.Equal(original, Assert.Single(history.Load()));
            Assert.Equal(originalBytes, File.ReadAllBytes(path));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static OvertimeRecord Record(int day, TimeSpan duration)
    {
        DateTime start = new(2026, 11, day, 13, 0, 0);
        return new(DateOnly.FromDateTime(start), start, null, start + duration, duration.Ticks);
    }

    private sealed class StateStore : ICountdownStateStore
    {
        public CountdownState? Load() => null;
        public void Save(CountdownState state) { }
        public void Clear() { }
    }
}
