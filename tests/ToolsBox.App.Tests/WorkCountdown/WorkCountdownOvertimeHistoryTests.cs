using System.Collections;
using System.IO;
using ToolsBox.App.Infrastructure;
using ToolsBox.App.WorkCountdown;
using ToolsBox.Core.WorkCountdown;

namespace ToolsBox.App.Tests.WorkCountdown;

public sealed class WorkCountdownOvertimeHistoryTests
{
    [Fact]
    public void RecoveryAfterUnreadableHistoryNeverRollsBackANewerRecordedFinish()
    {
        DateTime start = new(2026, 10, 23, 9, 30, 0), normal = start.AddHours(9), later = start.Date.AddHours(21);
        var history = new FailingHistory();
        history.Upsert(new(new(2026, 10, 23), start, normal, later, TimeSpan.FromHours(2).Ticks));
        history.FailRead = true;
        var state = new StateStore { State = new(new(2026, 10, 23), "09:30", CountdownDayMode.Workday, 0, start.Date.AddHours(20)) };
        using var vm = new WorkCountdownViewModel(() => later.AddDays(1), state, false, history);
        Assert.NotEmpty(vm.OvertimeHistoryError);
        history.FailRead = false;
        vm.RefreshOvertimeHistoryCommand.Execute(null);
        Assert.Equal(later, Assert.Single(history.Load()).FinishedAt);
        Assert.Equal("", vm.OvertimeHistoryError);
    }

    [Fact]
    public void FailedHistoryWriteIsVisibleAndRefreshRetriesWithoutDoubleCounting()
    {
        DateTime now = new(2026, 10, 23, 20, 0, 0);
        var state = new StateStore();
        var history = new FailingHistory();
        using var vm = new WorkCountdownViewModel(() => now, state, false, history);
        vm.StartTimeText = "09:30";
        vm.StartCommand.Execute(null);
        history.FailWrite = true;
        vm.FinishCommand.Execute(null);
        Assert.True(vm.IsFinished);
        Assert.Equal(now, state.State!.FinishedAt);
        Assert.Contains("尚未保存", vm.OvertimeHistoryError);
        Assert.Empty(vm.OvertimeRecords);
        vm.ResetCommand.Execute(null);
        history.FailWrite = false;
        vm.RefreshOvertimeHistoryCommand.Execute(null);
        vm.RefreshOvertimeHistoryCommand.Execute(null);
        Assert.Single(vm.OvertimeRecords);
        Assert.Equal("", vm.OvertimeHistoryError);
        Assert.Equal(1, history.SuccessfulWrites);
    }

    [Fact]
    public void RestoringStaleCountdownDoesNotReplaceALaterHistoryEntry()
    {
        var history = new MemoryOvertimeHistoryStore();
        DateTime start = new(2026, 10, 23, 9, 30, 0), normal = start.AddHours(9), later = start.Date.AddHours(21);
        history.Upsert(new(new(2026, 10, 23), start, normal, later, TimeSpan.FromHours(2).Ticks));
        var state = new StateStore { State = new(new(2026, 10, 23), "09:30", CountdownDayMode.Workday, 0, start.Date.AddHours(20)) };
        using var vm = new WorkCountdownViewModel(() => later.AddDays(1), state, false, history);
        Assert.Equal(later, Assert.Single(history.Load()).FinishedAt);
    }

    [Fact]
    public void LateArrivalAfterNormalEndDoesNotCountTimeBeforeArrival()
    {
        DateTime now = new(2026, 10, 23, 20, 0, 0);
        using var vm = new WorkCountdownViewModel(() => now, new StateStore(), false);
        vm.StartTimeText = "19:30";
        vm.StartCommand.Execute(null);
        vm.FinishCommand.Execute(null);
        Assert.Empty(vm.OvertimeRecords);
        Assert.Equal("", vm.OvertimeHistoryError);
    }

    [Theory]
    [InlineData(18, 0, "0小时")]
    [InlineData(19, 15, "0小时")]
    [InlineData(21, 0, "2小时")]
    public void FinishRecordsNetActualOvertimeNotTheDraftOrPlannedHours(int hour, int minute, string expected)
    {
        DateTime now = new(2026, 10, 23, 10, 0, 0);
        using var vm = new WorkCountdownViewModel(() => now, new StateStore(), false);
        vm.DayMode = CountdownDayMode.Workday;
        vm.StartTimeText = "09:30";
        vm.OvertimeText = "2";
        vm.StartCommand.Execute(null);
        vm.StartTimeText = "07:30";
        vm.OvertimeText = "8";
        vm.DayMode = CountdownDayMode.RestDay;
        now = new(2026, 10, 23, hour, minute, 0);
        vm.FinishCommand.Execute(null);
        Assert.Equal("", vm.OvertimeHistoryError);
        Assert.Equal("09:30", vm.Schedule!.Start.ToString("HH:mm"));
        Assert.NotNull(vm.Schedule.NormalEnd);
        if (expected == "0小时")
        {
            Assert.Empty(Rows(vm));
            Assert.Equal("已记录 0 天 · 加班合计 0小时", vm.OvertimeSummaryText);
            return;
        }
        var row = Assert.Single(Rows(vm));
        Assert.Equal(expected, Get<string>(row, "DurationText"));
        Assert.Equal("09:30", Get<string>(row, "StartedAtText"));
        Assert.Equal("2026-10-23", Get<string>(row, "DateText"));
        Assert.Equal("工作日", Get<string>(row, "DayTypeText"));
        Assert.Equal("", Get<string>(vm, "OvertimeHistoryError"));
    }

    [Fact]
    public void RestDayCountsAllActualWorkMinusLunchAndDinnerIncludingUnplannedOverrun()
    {
        DateTime now = new(2026, 10, 24, 9, 0, 0);
        using var vm = new WorkCountdownViewModel(() => now, new StateStore(), false);
        vm.StartTimeText = "08:00";
        vm.OvertimeText = "4";
        vm.StartCommand.Execute(null);
        now = now.Date.AddHours(20);
        vm.FinishCommand.Execute(null);
        var row = Assert.Single(Rows(vm));
        Assert.Equal("10小时", Get<string>(row, "DurationText"));
        Assert.Equal("休息日", Get<string>(row, "DayTypeText"));
        Assert.Equal("已记录 1 天 · 加班合计 10小时", Get<string>(vm, "OvertimeSummaryText"));
    }

    [Fact]
    public void SameDateRestartReplacesAndResetDoesNotDeleteHistory()
    {
        DateTime now = new(2026, 10, 23, 19, 0, 0);
        using var vm = new WorkCountdownViewModel(() => now, new StateStore(), false);
        vm.StartTimeText = "09:30";
        vm.StartCommand.Execute(null);
        vm.FinishCommand.Execute(null);
        vm.FinishCommand.Execute(null);
        Assert.Empty(Rows(vm));
        now = now.Date.AddHours(21);
        vm.StartCommand.Execute(null);
        vm.FinishCommand.Execute(null);
        Assert.Contains("2小时", Get<string>(Assert.Single(Rows(vm)), "DurationText"));
        vm.ResetCommand.Execute(null);
        Assert.Single(Rows(vm));
    }

    [Fact]
    public void NewMonthStartsAtZeroAndPreviousMonthRemainsBrowsable()
    {
        DateTime now = new(2026, 10, 30, 20, 0, 0);
        using var vm = new WorkCountdownViewModel(() => now, new StateStore(), false);
        vm.StartTimeText = "09:30";
        vm.StartCommand.Execute(null);
        vm.FinishCommand.Execute(null);
        Assert.Single(Rows(vm));
        now = new(2026, 11, 1, 9, 0, 0);
        vm.Refresh();
        Assert.Equal("2026年11月", Get<string>(vm, "OvertimeMonthText"));
        Assert.Empty(Rows(vm));
        Assert.Contains("0小时", Get<string>(vm, "OvertimeSummaryText"));
        Get<RelayCommand>(vm, "PreviousOvertimeMonthCommand").Execute(null);
        Assert.Equal("2026年10月", Get<string>(vm, "OvertimeMonthText"));
        Assert.Single(Rows(vm));
        vm.Refresh();
        Assert.Single(Rows(vm));
        Get<RelayCommand>(vm, "CurrentOvertimeMonthCommand").Execute(null);
        Assert.Empty(Rows(vm));
    }

    [Fact]
    public void JsonStateUsesSiblingHistoryAndRecoversThePreviousDaysFinish()
    {
        string root = Path.Combine(Path.GetTempPath(), "ToolsBox-overtime-vm-" + Guid.NewGuid().ToString("N"));
        try
        {
            var stateStore = new JsonCountdownStateStore(Path.Combine(root, "state.json"));
            stateStore.Save(new(new(2026, 10, 23), "09:30", CountdownDayMode.Workday, 0,
                new DateTime(2026, 10, 23, 20, 0, 0)));
            using (var vm = new WorkCountdownViewModel(() => new(2026, 10, 24, 9, 0, 0), stateStore, false))
            {
                Assert.Null(vm.Schedule);
                Assert.Contains("1小时", Get<string>(Assert.Single(Rows(vm)), "DurationText"));
            }
            Assert.True(File.Exists(Path.Combine(root, "overtime-history.json")));
            using var reopened = new WorkCountdownViewModel(() => new(2026, 10, 24, 9, 0, 0), stateStore, false);
            Assert.Single(Rows(reopened));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void CrossMonthOvernightFinishBelongsToItsWorkDateAndCountsOnlyCompleteHours()
    {
        DateTime now = new(2026, 10, 31, 9, 0, 0);
        using var vm = new WorkCountdownViewModel(() => now, new StateStore(), false);
        vm.StartTimeText = "08:00";
        vm.OvertimeText = "4";
        vm.StartCommand.Execute(null);
        now = new(2026, 11, 1, 0, 0, 30);
        vm.FinishCommand.Execute(null);
        Assert.Empty(Rows(vm));
        Get<RelayCommand>(vm, "PreviousOvertimeMonthCommand").Execute(null);
        var row = Assert.Single(Rows(vm));
        Assert.Equal("2026-10-31", Get<string>(row, "DateText"));
        Assert.Equal("11-01 00:00", Get<string>(row, "FinishedAtText"));
        Assert.Equal("14小时", Get<string>(row, "DurationText"));
        Assert.Equal(new TimeSpan(14, 30, 30).Ticks, Assert.Single(vm.OvertimeRecords).Record.OvertimeTicks);
    }

    [Fact]
    public void ManualEntryAddsDateAndWholeHoursAndReplacesSameDate()
    {
        DateTime now = new(2026, 11, 7, 12, 0, 0);
        var history = new MemoryOvertimeHistoryStore();
        using var vm = new WorkCountdownViewModel(() => now, new StateStore(), false, history);

        vm.ManualOvertimeDateText = "2026-11-05";
        vm.ManualOvertimeHoursText = "3";
        vm.SaveManualOvertimeCommand.Execute(null);

        Assert.Equal("", vm.OvertimeHistoryError);
        var row = Assert.Single(Rows(vm));
        Assert.Equal("2026-11-05", Get<string>(row, "DateText"));
        Assert.Equal("手动录入", Get<string>(row, "DayTypeText"));
        Assert.Equal("—", Get<string>(row, "StartedAtText"));
        Assert.Equal("—", Get<string>(row, "FinishedAtText"));
        Assert.Equal("3小时", Get<string>(row, "DurationText"));
        Assert.Equal("已记录 1 天 · 加班合计 3小时", vm.OvertimeSummaryText);
        Assert.True(Assert.Single(history.Load()).Manual);

        vm.ManualOvertimeDateText = "2026/11/06";
        vm.ManualOvertimeHoursText = "5";
        vm.SaveManualOvertimeCommand.Execute(null);

        Assert.Equal("已记录 2 天 · 加班合计 8小时", vm.OvertimeSummaryText);
        Assert.Equal("5小时", Get<string>(Rows(vm)[0], "DurationText"));
        Assert.Equal(2, history.Load().Count);

        vm.ManualOvertimeHoursText = "2";
        vm.SaveManualOvertimeCommand.Execute(null);
        var replaced = Assert.Single(history.Load(), record => record.WorkDate == new DateOnly(2026, 11, 6));
        Assert.Equal(TimeSpan.FromHours(2).Ticks, replaced.OvertimeTicks);
        Assert.Equal("已记录 2 天 · 加班合计 5小时", vm.OvertimeSummaryText);
    }

    [Theory]
    [InlineData("2026-11-05", "0")]
    [InlineData("2026-11-05", "25")]
    [InlineData("2026-11-05", "1.5")]
    [InlineData("2026-11-05", "abc")]
    [InlineData("2026-11-08", "2")]
    [InlineData("2026-13-01", "2")]
    [InlineData("", "2")]
    public void InvalidManualEntryIsRejectedWithoutWritingHistory(string date, string hours)
    {
        DateTime now = new(2026, 11, 7, 12, 0, 0);
        var history = new MemoryOvertimeHistoryStore();
        using var vm = new WorkCountdownViewModel(() => now, new StateStore(), false, history);

        vm.ManualOvertimeDateText = date;
        vm.ManualOvertimeHoursText = hours;
        vm.SaveManualOvertimeCommand.Execute(null);

        Assert.NotEmpty(vm.OvertimeHistoryError);
        Assert.Empty(Rows(vm));
        Assert.Empty(history.Load());
        Assert.Equal("已记录 0 天 · 加班合计 0小时", vm.OvertimeSummaryText);
    }

    [Fact]
    public void ManualEntryAutomaticallyShowsItsOwnMonth()
    {
        DateTime now = new(2026, 11, 7, 12, 0, 0);
        using var vm = new WorkCountdownViewModel(() => now, new StateStore(), false, new MemoryOvertimeHistoryStore());
        vm.ManualOvertimeDateText = "2026-10-31";
        vm.ManualOvertimeHoursText = "4";
        vm.SaveManualOvertimeCommand.Execute(null);

        Assert.Equal("2026年10月", vm.OvertimeMonthText);
        Assert.Equal("4小时", Get<string>(Assert.Single(Rows(vm)), "DurationText"));

        vm.CurrentOvertimeMonthCommand.Execute(null);
        Assert.Equal("2026年11月", vm.OvertimeMonthText);
        Assert.Empty(Rows(vm));

        vm.PreviousOvertimeMonthCommand.Execute(null);
        Assert.Equal("2026年10月", vm.OvertimeMonthText);
        Assert.Single(Rows(vm));
    }

    [Fact]
    public void ManualEntryIsNotOverwrittenByStaleFinishRecovery()
    {
        var date = new DateOnly(2026, 11, 5);
        var start = date.ToDateTime(TimeOnly.MinValue);
        var manual = new OvertimeRecord(date, start, null, start.AddHours(3), TimeSpan.FromHours(3).Ticks, true);
        var history = new MemoryOvertimeHistoryStore();
        history.Upsert(manual);
        var state = new StateStore
        {
            State = new(date, "09:30", CountdownDayMode.Workday, 0, new DateTime(2026, 11, 5, 20, 0, 0))
        };

        using var vm = new WorkCountdownViewModel(() => new(2026, 11, 6, 9, 0, 0), state, false, history);

        var stored = Assert.Single(history.Load());
        Assert.True(stored.Manual);
        Assert.Equal(manual, stored);
        Assert.Equal("3小时", Get<string>(Assert.Single(Rows(vm)), "DurationText"));
    }

    [Fact]
    public void ManualEntrySurvivesJsonRoundTrip()
    {
        string root = Path.Combine(Path.GetTempPath(), "ToolsBox-manual-overtime-" + Guid.NewGuid().ToString("N"));
        try
        {
            string path = Path.Combine(root, "overtime-history.json");
            using (var vm = new WorkCountdownViewModel(() => new(2026, 11, 7, 12, 0, 0),
                       new StateStore(), false, new JsonOvertimeHistoryStore(path)))
            {
                vm.ManualOvertimeDateText = "2026-11-06";
                vm.ManualOvertimeHoursText = "6";
                vm.SaveManualOvertimeCommand.Execute(null);
            }

            using var reopened = new WorkCountdownViewModel(() => new(2026, 11, 7, 12, 0, 0),
                new StateStore(), false, new JsonOvertimeHistoryStore(path));
            var row = Assert.Single(Rows(reopened));
            Assert.Equal("2026-11-06", Get<string>(row, "DateText"));
            Assert.Equal("手动录入", Get<string>(row, "DayTypeText"));
            Assert.Equal("6小时", Get<string>(row, "DurationText"));
            Assert.True(Assert.Single(reopened.OvertimeRecords).Record.Manual);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void ManualEntryCanBeEditedBySelectingAndChangingDateAndHours()
    {
        DateTime now = new(2026, 11, 7, 12, 0, 0);
        var history = new MemoryOvertimeHistoryStore();
        using var vm = new WorkCountdownViewModel(() => now, new StateStore(), false, history);
        vm.ManualOvertimeDateText = "2026-11-05";
        vm.ManualOvertimeHoursText = "3";
        vm.SaveManualOvertimeCommand.Execute(null);

        vm.SelectedOvertimeRecord = Assert.IsType<OvertimeRecordRow>(Assert.Single(Rows(vm)));
        Assert.True(vm.EditSelectedOvertimeCommand.CanExecute(null));
        vm.EditSelectedOvertimeCommand.Execute(null);

        Assert.True(vm.IsEditingOvertime);
        Assert.Equal("2026-11-05", vm.ManualOvertimeDateText);
        Assert.Equal("3", vm.ManualOvertimeHoursText);
        Assert.Equal("保存修改", vm.SaveManualOvertimeText);
        Assert.Contains("正在编辑 2026-11-05", vm.ManualOvertimeHint);

        vm.ManualOvertimeHoursText = "5";
        vm.SaveManualOvertimeCommand.Execute(null);

        Assert.False(vm.IsEditingOvertime);
        Assert.Equal("保存记录", vm.SaveManualOvertimeText);
        var edited = Assert.IsType<OvertimeRecordRow>(Assert.Single(Rows(vm)));
        Assert.Equal("2026-11-05", edited.DateText);
        Assert.Equal("5小时", edited.DurationText);
        Assert.Equal("已记录 1 天 · 加班合计 5小时", vm.OvertimeSummaryText);
        Assert.Equal(TimeSpan.FromHours(5).Ticks, Assert.Single(history.Load()).OvertimeTicks);

        vm.SelectedOvertimeRecord = edited;
        vm.EditSelectedOvertimeCommand.Execute(null);
        vm.ManualOvertimeDateText = "2026-11-04";
        vm.ManualOvertimeHoursText = "2";
        vm.SaveManualOvertimeCommand.Execute(null);

        var moved = Assert.Single(history.Load());
        Assert.Equal(new DateOnly(2026, 11, 4), moved.WorkDate);
        Assert.Equal(TimeSpan.FromHours(2).Ticks, moved.OvertimeTicks);
        Assert.Equal("2026-11-04", Get<string>(Assert.Single(Rows(vm)), "DateText"));
        Assert.Equal("已记录 1 天 · 加班合计 2小时", vm.OvertimeSummaryText);
    }

    [Fact]
    public void CancelEditingRestoresTheDraftWithoutChangingTheRecord()
    {
        DateTime now = new(2026, 11, 7, 12, 0, 0);
        var history = new MemoryOvertimeHistoryStore();
        using var vm = new WorkCountdownViewModel(() => now, new StateStore(), false, history);
        vm.ManualOvertimeDateText = "2026-11-05";
        vm.ManualOvertimeHoursText = "3";
        vm.SaveManualOvertimeCommand.Execute(null);
        var original = Assert.Single(history.Load());

        vm.SelectedOvertimeRecord = Assert.IsType<OvertimeRecordRow>(Assert.Single(Rows(vm)));
        vm.EditSelectedOvertimeCommand.Execute(null);
        vm.ManualOvertimeDateText = "2026-11-01";
        vm.ManualOvertimeHoursText = "9";
        vm.CancelEditOvertimeCommand.Execute(null);

        Assert.False(vm.IsEditingOvertime);
        Assert.Equal("2026-11-07", vm.ManualOvertimeDateText);
        Assert.Equal("", vm.ManualOvertimeHoursText);
        Assert.Equal(original, Assert.Single(history.Load()));
    }

    [Fact]
    public void EditingAnAutomaticRecordConvertsItToAManualEntry()
    {
        DateTime now = new(2026, 11, 6, 10, 0, 0);
        var history = new MemoryOvertimeHistoryStore();
        using var vm = new WorkCountdownViewModel(() => now, new StateStore(), false, history);
        vm.DayMode = CountdownDayMode.Workday;
        vm.StartTimeText = "09:30";
        vm.StartCommand.Execute(null);
        now = new(2026, 11, 6, 21, 0, 0);
        vm.FinishCommand.Execute(null);
        var automatic = Assert.IsType<OvertimeRecordRow>(Assert.Single(Rows(vm)));
        Assert.False(automatic.Record.Manual);
        Assert.Equal("工作日", automatic.DayTypeText);
        Assert.Equal("2小时", automatic.DurationText);

        vm.SelectedOvertimeRecord = automatic;
        vm.EditSelectedOvertimeCommand.Execute(null);
        vm.ManualOvertimeHoursText = "4";
        vm.SaveManualOvertimeCommand.Execute(null);

        var edited = Assert.Single(history.Load());
        Assert.True(edited.Manual);
        Assert.Equal(new DateOnly(2026, 11, 6), edited.WorkDate);
        Assert.Equal(TimeSpan.FromHours(4).Ticks, edited.OvertimeTicks);
        var row = Assert.IsType<OvertimeRecordRow>(Assert.Single(Rows(vm)));
        Assert.Equal("手动录入", row.DayTypeText);
        Assert.Equal("4小时", row.DurationText);
    }

    [Fact]
    public void EditRequiresASelectedRow()
    {
        using var vm = new WorkCountdownViewModel(() => new(2026, 11, 7, 12, 0, 0),
            new StateStore(), false, new MemoryOvertimeHistoryStore());
        Assert.False(vm.EditSelectedOvertimeCommand.CanExecute(null));
        vm.EditSelectedOvertimeCommand.Execute(null);
        Assert.Contains("请先在列表中选择", vm.OvertimeHistoryError);
        Assert.False(vm.IsEditingOvertime);
    }

    private static object[] Rows(object vm) => Get<IEnumerable>(vm, "OvertimeRecords").Cast<object>().ToArray();
    private static T Get<T>(object target, string name)
    {
        var property = target.GetType().GetProperty(name);
        Assert.NotNull(property);
        return Assert.IsAssignableFrom<T>(property!.GetValue(target));
    }

    private sealed class StateStore : ICountdownStateStore
    {
        public CountdownState? State;
        public CountdownState? Load() => State;
        public void Save(CountdownState state) => State = state;
        public void Clear() => State = null;
    }

    private sealed class FailingHistory : IOvertimeHistoryStore
    {
        private readonly MemoryOvertimeHistoryStore _inner = new();
        public bool FailWrite;
        public bool FailRead;
        public int SuccessfulWrites;
        public IReadOnlyList<OvertimeRecord> Load() => FailRead ? throw new IOException("synthetic read failure") : _inner.Load();
        public void Upsert(OvertimeRecord record)
        {
            if (FailWrite || FailRead) throw new IOException("synthetic write failure");
            _inner.Upsert(record);
            SuccessfulWrites++;
        }
        public void Remove(DateOnly workDate)
        {
            if (FailWrite || FailRead) throw new IOException("synthetic write failure");
            _inner.Remove(workDate);
        }
    }
}
