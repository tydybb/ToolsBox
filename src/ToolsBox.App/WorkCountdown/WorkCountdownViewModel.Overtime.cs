using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Threading;
using ToolsBox.App.Infrastructure;
using ToolsBox.Core.WorkCountdown;

namespace ToolsBox.App.WorkCountdown;

public sealed record OvertimeRecordRow(OvertimeRecord Record)
{
    public string DateText => Record.WorkDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public string DayTypeText => Record.Manual ? "手动录入" : Record.NormalEnd.HasValue ? "工作日" : "休息日";
    public string StartedAtText => Record.Manual ? "—" : Record.StartedAt.ToString("HH:mm", CultureInfo.InvariantCulture);
    public string FinishedAtText => Record.Manual ? "—" : Record.FinishedAt.ToString(
        Record.FinishedAt.Date == Record.StartedAt.Date ? "HH:mm" : "MM-dd HH:mm", CultureInfo.InvariantCulture);
    public long WholeHours => Record.OvertimeTicks / TimeSpan.TicksPerHour;
    public string DurationText => $"{WholeHours}小时";
}

public sealed partial class WorkCountdownViewModel
{
    private readonly IOvertimeHistoryStore _historyStore;
    private IReadOnlyList<OvertimeRecord> _allOvertimeRecords = [];
    private readonly Dictionary<DateOnly, (OvertimeRecord Record, bool IsRecovery)> _pendingOvertime = [];
    private DateTime _selectedOvertimeMonth;
    private bool _followCurrentOvertimeMonth = true;
    private string _overtimeHistoryError = "";
    private string _manualOvertimeDateText = "";
    private string _manualOvertimeHoursText = "";
    private string _overtimeSummary = "";
    private OvertimeRecordRow? _selectedOvertimeRecord;
    private OvertimeRecord? _editingOvertimeRecord;
    private DispatcherTimer? _overtimeMonthTimer;

    public ObservableCollection<OvertimeRecordRow> OvertimeRecords { get; } = [];
    public string OvertimeMonthText => _selectedOvertimeMonth.ToString("yyyy年MM月", CultureInfo.InvariantCulture);
    public string OvertimeSummaryText => _overtimeSummary;
    public string OvertimeHistoryError { get => _overtimeHistoryError; private set => SetProperty(ref _overtimeHistoryError, value); }
    public string ManualOvertimeDateText { get => _manualOvertimeDateText; set => SetProperty(ref _manualOvertimeDateText, value); }
    public string ManualOvertimeHoursText { get => _manualOvertimeHoursText; set => SetProperty(ref _manualOvertimeHoursText, value); }
    public OvertimeRecordRow? SelectedOvertimeRecord
    {
        get => _selectedOvertimeRecord;
        set
        {
            if (SetProperty(ref _selectedOvertimeRecord, value)) EditSelectedOvertimeCommand.RaiseCanExecuteChanged();
        }
    }
    public bool IsEditingOvertime => _editingOvertimeRecord is not null;
    public string SaveManualOvertimeText => IsEditingOvertime ? "保存修改" : "保存记录";
    public string ManualOvertimeHint => IsEditingOvertime
        ? $"正在编辑 {_editingOvertimeRecord!.WorkDate:yyyy-MM-dd} 的记录；保存后会按手动记录处理，同一天会覆盖原记录。"
        : "手动记录按上班日期归档，保存后立即计入所选月份；同一天会覆盖原记录。";
    public bool HasOvertimeRecords => OvertimeRecords.Count > 0;
    public bool HasNoOvertimeRecords => !HasOvertimeRecords;
    public RelayCommand PreviousOvertimeMonthCommand { get; private set; } = null!;
    public RelayCommand NextOvertimeMonthCommand { get; private set; } = null!;
    public RelayCommand CurrentOvertimeMonthCommand { get; private set; } = null!;
    public RelayCommand RefreshOvertimeHistoryCommand { get; private set; } = null!;
    public RelayCommand SaveManualOvertimeCommand { get; private set; } = null!;
    public RelayCommand EditSelectedOvertimeCommand { get; private set; } = null!;
    public RelayCommand CancelEditOvertimeCommand { get; private set; } = null!;

    private static IOvertimeHistoryStore DefaultHistoryStore(ICountdownStateStore stateStore) => stateStore is JsonCountdownStateStore json
        ? new JsonOvertimeHistoryStore(Path.Combine(Path.GetDirectoryName(json.FilePath)!, "overtime-history.json"))
        : new MemoryOvertimeHistoryStore();

    private void InitializeOvertimeHistory()
    {
        _selectedOvertimeMonth = MonthOf(_now());
        PreviousOvertimeMonthCommand = new RelayCommand(() => SelectOvertimeMonth(-1),
            () => !_disposed && _selectedOvertimeMonth > DateTime.MinValue);
        NextOvertimeMonthCommand = new RelayCommand(() => SelectOvertimeMonth(1),
            () => !_disposed && _selectedOvertimeMonth < new DateTime(9999, 12, 1));
        CurrentOvertimeMonthCommand = new RelayCommand(() =>
        {
            if (_disposed) return;
            _followCurrentOvertimeMonth = true;
            _selectedOvertimeMonth = MonthOf(_now());
            RefreshOvertimeHistory();
        }, () => !_disposed);
        RefreshOvertimeHistoryCommand = new RelayCommand(RefreshOvertimeHistory, () => !_disposed);
        SaveManualOvertimeCommand = new RelayCommand(SaveManualOvertime, () => !_disposed);
        EditSelectedOvertimeCommand = new RelayCommand(BeginEditOvertime, () => !_disposed && SelectedOvertimeRecord is not null);
        CancelEditOvertimeCommand = new RelayCommand(CancelEditOvertime, () => !_disposed && IsEditingOvertime);
        _manualOvertimeDateText = _currentTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        RefreshOvertimeHistory();
    }

    private void SelectOvertimeMonth(int offset)
    {
        if (_disposed || offset < 0 && _selectedOvertimeMonth == DateTime.MinValue
            || offset > 0 && _selectedOvertimeMonth == new DateTime(9999, 12, 1)) return;
        _followCurrentOvertimeMonth = false;
        _selectedOvertimeMonth = _selectedOvertimeMonth.AddMonths(offset);
        RefreshOvertimeHistory();
    }

    private void RefreshOvertimeHistory()
    {
        if (_disposed) return;
        if (_followCurrentOvertimeMonth) _selectedOvertimeMonth = MonthOf(_now());
        bool saved = PersistPendingOvertime();
        try
        {
            _allOvertimeRecords = _historyStore.Load();
            if (saved) OvertimeHistoryError = "";
        }
        catch (Exception error) when (IsStorageError(error))
        {
            OvertimeHistoryError = "无法读取加班记录；请检查文件或权限后点击“刷新”重试，原文件未被清空。";
        }
        ShowOvertimeMonth();
    }

    private void SaveManualOvertime()
    {
        if (_disposed) return;
        if (!TryParseManualDate(ManualOvertimeDateText, out DateOnly workDate))
        {
            OvertimeHistoryError = "请输入有效的加班日期，例如 2026-11-30。";
            return;
        }
        DateTime now = _now();
        if (workDate > DateOnly.FromDateTime(now))
        {
            OvertimeHistoryError = "加班日期不能晚于今天。";
            return;
        }
        if (!int.TryParse(ManualOvertimeHoursText?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int hours)
            || hours is < 1 or > 24)
        {
            OvertimeHistoryError = "请输入 1 到 24 之间的整数加班小时。";
            return;
        }

        DateTime start = workDate.ToDateTime(TimeOnly.MinValue);
        var record = new OvertimeRecord(workDate, start, null, start.AddHours(hours),
            TimeSpan.FromHours(hours).Ticks, true);
        OvertimeRecord? editing = _editingOvertimeRecord;
        try
        {
            record.Validate();
            if (editing is not null) _historyStore.Replace(editing.WorkDate, record);
            else _historyStore.Upsert(record);
        }
        catch (Exception error) when (IsStorageError(error))
        {
            OvertimeHistoryError = "无法保存手动加班记录；请检查文件或权限后点击“刷新”重试。";
            return;
        }

        _pendingOvertime.Remove(workDate);
        if (editing is not null) _pendingOvertime.Remove(editing.WorkDate);
        _editingOvertimeRecord = null;
        ManualOvertimeDateText = workDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        ManualOvertimeHoursText = "";
        NotifyEditingOvertime();
        _selectedOvertimeMonth = MonthOf(start);
        _followCurrentOvertimeMonth = _selectedOvertimeMonth == MonthOf(now);
        RefreshOvertimeHistory();
    }

    private void BeginEditOvertime()
    {
        if (_disposed) return;
        if (SelectedOvertimeRecord is not { } selected)
        {
            OvertimeHistoryError = "请先在列表中选择要编辑的加班记录。";
            return;
        }
        _editingOvertimeRecord = selected.Record;
        ManualOvertimeDateText = selected.DateText;
        ManualOvertimeHoursText = selected.WholeHours.ToString(CultureInfo.InvariantCulture);
        OvertimeHistoryError = "";
        NotifyEditingOvertime();
    }

    private void CancelEditOvertime()
    {
        if (_disposed) return;
        _editingOvertimeRecord = null;
        ManualOvertimeDateText = _currentTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        ManualOvertimeHoursText = "";
        OvertimeHistoryError = "";
        NotifyEditingOvertime();
    }

    private void NotifyEditingOvertime()
    {
        foreach (string property in new[] { nameof(IsEditingOvertime), nameof(SaveManualOvertimeText), nameof(ManualOvertimeHint) })
            OnPropertyChanged(property);
        EditSelectedOvertimeCommand.RaiseCanExecuteChanged();
        CancelEditOvertimeCommand.RaiseCanExecuteChanged();
    }

    private static bool TryParseManualDate(string? text, out DateOnly date) => DateOnly.TryParseExact(
        text?.Trim(), ["yyyy-MM-dd", "yyyy-M-d", "yyyy/M/d", "yyyy/MM/dd"],
        CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private bool PersistPendingOvertime()
    {
        foreach (var pair in _pendingOvertime.ToArray())
        {
            try
            {
                if (pair.Value.IsRecovery) _historyStore.UpsertIfNewer(pair.Value.Record);
                else _historyStore.Upsert(pair.Value.Record);
                _pendingOvertime.Remove(pair.Key);
            }
            catch (Exception error) when (IsStorageError(error))
            {
                OvertimeHistoryError = "已下班，但加班记录尚未保存；请检查文件或权限后点击“刷新”重试。";
                return false;
            }
        }
        return true;
    }

    private static OvertimeRecord MakeOvertimeRecord(CountdownState state, WorkSchedule schedule)
    {
        DateTime overtimeStart = schedule.NormalEnd ?? schedule.Start;
        if (overtimeStart < schedule.Start) overtimeStart = schedule.Start;
        var record = new OvertimeRecord(state.WorkDate, schedule.Start, schedule.NormalEnd, state.FinishedAt!.Value,
            CountdownCalculator.CalculateActualOvertime(overtimeStart, state.FinishedAt.Value).Ticks);
        record.Validate();
        return record;
    }

    private void SaveFinishedOvertime(CountdownState state, WorkSchedule schedule)
    {
        try { _pendingOvertime[state.WorkDate] = (MakeOvertimeRecord(state, schedule), false); }
        catch (Exception error) when (IsStorageError(error))
        {
            OvertimeHistoryError = "已下班，但本次时间无效，无法生成加班记录。";
            return;
        }
        RefreshOvertimeHistory();
    }

    internal void SyncPreviousOvertime(DateTime start, DateTime end)
    {
        var date = DateOnly.FromDateTime(start);
        if (date != DateOnly.FromDateTime(_now()).AddDays(-1) || end < start || end > _now() || start.TimeOfDay < TimeSpan.FromHours(7.5)) return;
        var existing = _allOvertimeRecords.FirstOrDefault(r => r.WorkDate == date);
        if (existing is { Manual: true } || existing?.FinishedAt >= end) return;
        var kind = existing is null ? ChinaWorkCalendar.GetDay(date).Kind :
            existing.NormalEnd.HasValue ? DayKind.Workday : DayKind.RestDay;
        if (kind == DayKind.Unknown) return;
        DateTime? normalEnd = kind == DayKind.Workday
            ? CountdownCalculator.Calculate(date, new TimeOnly(start.Hour, start.Minute), kind, 0).NormalEnd
            : null;
        SavePunchOvertime(start, end, normalEnd, previousDay: true);
    }

    private void SavePunchOvertime(DateTime start, DateTime end, DateTime? normalEnd, bool previousDay)
    {
        var date = DateOnly.FromDateTime(start);
        if (!previousDay && _allOvertimeRecords.Any(r => r.WorkDate == date && r.Manual)) return;
        DateTime overtimeStart = normalEnd is DateTime normal && normal > start ? normal : start;
        var record = new OvertimeRecord(date, start, normalEnd, end,
            CountdownCalculator.CalculateActualOvertime(overtimeStart, end).Ticks);
        _pendingOvertime[date] = (record, previousDay);
        RefreshOvertimeHistory();
    }

    private void RecoverFinishedOvertime(CountdownState state)
    {
        if (state.FinishedAt is not DateTime finished || finished > _now()) return;
        // A stale countdown state must never overwrite a later explicit record or a manual entry.
        if (_allOvertimeRecords.Any(r => r.WorkDate == state.WorkDate
            && (r.Manual || r.FinishedAt >= finished))) return;
        try { _pendingOvertime[state.WorkDate] = (MakeOvertimeRecord(state, Calculate(state)), true); }
        catch (Exception error) when (IsStorageError(error))
        {
            OvertimeHistoryError = "上次下班记录的时间无效，未自动补记；已有加班历史保持不变。";
            return;
        }
        RefreshOvertimeHistory();
    }

    private void ShowOvertimeMonth()
    {
        SelectedOvertimeRecord = null;
        OvertimeRecords.Clear();
        // Keep raw settlements for same-day corrections and recovery ordering, but list only credited hours.
        var selected = _allOvertimeRecords.Where(r => r.OvertimeTicks >= TimeSpan.TicksPerHour
            && r.WorkDate.Year == _selectedOvertimeMonth.Year
            && r.WorkDate.Month == _selectedOvertimeMonth.Month).OrderByDescending(r => r.WorkDate).ToArray();
        foreach (var record in selected) OvertimeRecords.Add(new(record));
        long hours = OvertimeRecords.Sum(row => row.WholeHours);
        _overtimeSummary = $"已记录 {selected.Length} 天 · 加班合计 {hours}小时";
        foreach (string property in new[] { nameof(OvertimeMonthText), nameof(OvertimeSummaryText),
                     nameof(HasOvertimeRecords), nameof(HasNoOvertimeRecords) }) OnPropertyChanged(property);
        PreviousOvertimeMonthCommand.RaiseCanExecuteChanged();
        NextOvertimeMonthCommand.RaiseCanExecuteChanged();
    }

    private static DateTime MonthOf(DateTime value) => new(value.Year, value.Month, 1);

    private void FollowCurrentOvertimeMonth()
    {
        if (_followCurrentOvertimeMonth && _selectedOvertimeMonth != MonthOf(_now())) RefreshOvertimeHistory();
    }

    private void StartOvertimeMonthTimer()
    {
        // Finishing stops the countdown timer; month rollover still needs a lightweight check.
        _overtimeMonthTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(1) };
        _overtimeMonthTimer.Tick += OnOvertimeMonthTick;
        _overtimeMonthTimer.Start();
    }

    private void OnOvertimeMonthTick(object? sender, EventArgs e) => FollowCurrentOvertimeMonth();

    private void DisposeOvertimeHistory()
    {
        if (_overtimeMonthTimer is not null)
        {
            _overtimeMonthTimer.Stop();
            _overtimeMonthTimer.Tick -= OnOvertimeMonthTick;
        }
        PreviousOvertimeMonthCommand.RaiseCanExecuteChanged();
        NextOvertimeMonthCommand.RaiseCanExecuteChanged();
        CurrentOvertimeMonthCommand.RaiseCanExecuteChanged();
        RefreshOvertimeHistoryCommand.RaiseCanExecuteChanged();
        SaveManualOvertimeCommand.RaiseCanExecuteChanged();
        EditSelectedOvertimeCommand.RaiseCanExecuteChanged();
        CancelEditOvertimeCommand.RaiseCanExecuteChanged();
    }
}
