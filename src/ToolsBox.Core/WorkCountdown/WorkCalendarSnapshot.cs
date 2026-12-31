using System.Text.Json;

namespace ToolsBox.Core.WorkCountdown;

/// <summary>Immutable merged calendar: declared years are complete; adjacent-year exceptions stay date-specific.</summary>
public sealed class WorkCalendarSnapshot
{
    private static readonly HolidayYearData BuiltInYear = CreateBuiltInYear();
    public static WorkCalendarSnapshot BuiltIn { get; } = new([BuiltInYear]);

    private readonly HashSet<int> _years;
    private readonly Dictionary<DateOnly, HolidayDay> _days = new();
    private readonly Dictionary<DateOnly, HolidaySpan> _holidayAt = new();
    private readonly HolidaySpan[] _holidays;
    public IReadOnlyList<int> SupportedYears { get; }

    private WorkCalendarSnapshot(IEnumerable<HolidayYearData> documents)
    {
        HolidayYearData[] ordered = documents.OrderBy(document => document.Year).ToArray();
        _years = ordered.Select(document => document.Year).ToHashSet();
        SupportedYears = Array.AsReadOnly(_years.Order().ToArray());
        foreach (HolidayYearData document in ordered)
            foreach (HolidayDay day in document.Days)
                _days[day.Date] = day;

        var names = _days.Values.Where(day => day.IsOffDay).ToDictionary(day => day.Date, day => day.Name);
        foreach (HolidayDay day in _days.Values.Where(day => day.IsOffDay).OrderBy(day => day.Date))
        {
            ExtendWeekend(day, -1, names);
            ExtendWeekend(day, 1, names);
        }

        var spans = new List<HolidaySpan>();
        foreach (var pair in names.OrderBy(pair => pair.Key))
        {
            if (spans.Count > 0 && spans[^1].Name == pair.Value && spans[^1].End.DayNumber + 1 == pair.Key.DayNumber)
                spans[^1] = spans[^1] with { End = pair.Key };
            else
                spans.Add(new HolidaySpan(pair.Value, pair.Key, pair.Key));
        }
        _holidays = spans.ToArray();
        foreach (HolidaySpan span in _holidays)
            for (int day = span.Start.DayNumber; day <= span.End.DayNumber; day++)
                _holidayAt[DateOnly.FromDayNumber(day)] = span;
    }

    public static WorkCalendarSnapshot Create(IEnumerable<HolidayYearData> overrides)
    {
        ArgumentNullException.ThrowIfNull(overrides);
        var documents = new Dictionary<int, HolidayYearData> { [BuiltInYear.Year] = BuiltInYear };
        var seen = new HashSet<int>();
        foreach (HolidayYearData document in overrides)
        {
            if (document is null || !seen.Add(document.Year))
                throw new InvalidDataException("日历包含空文档或重复的年度文件。");
            documents[document.Year] = document;
        }
        return new WorkCalendarSnapshot(documents.Values);
    }

    public DayClassification GetDay(DateOnly date)
    {
        if (IsMakeupWorkday(date)) return new DayClassification(DayKind.Workday, "调休补班日");
        if (_holidayAt.TryGetValue(date, out HolidaySpan holiday))
            return new DayClassification(DayKind.RestDay, $"{holiday.Name}假期");
        if (!_years.Contains(date.Year))
            return new DayClassification(DayKind.Unknown, "暂无该年度节假日数据，请手动确认");
        return IsWeekend(date)
            ? new DayClassification(DayKind.RestDay, "周末休息日")
            : new DayClassification(DayKind.Workday, "工作日");
    }

    public HolidaySpan? GetHolidayAt(DateOnly date) => _holidayAt.TryGetValue(date, out HolidaySpan span) ? span : null;

    public HolidaySpan? NextHolidayAfter(DateOnly date)
    {
        if (GetDay(date).Kind == DayKind.Unknown) return null;
        foreach (HolidaySpan holiday in _holidays)
            if (holiday.Start > date) return holiday;
        return null;
    }

    public bool IsMakeupWorkday(DateOnly date) => _days.TryGetValue(date, out HolidayDay? day) && !day.IsOffDay;

    private void ExtendWeekend(HolidayDay seed, int direction, Dictionary<DateOnly, string> names)
    {
        int next = seed.Date.DayNumber + direction;
        while (next >= DateOnly.MinValue.DayNumber && next <= DateOnly.MaxValue.DayNumber)
        {
            DateOnly date = DateOnly.FromDayNumber(next);
            if (!IsWeekend(date) || !_years.Contains(date.Year)) break;
            if (_days.TryGetValue(date, out HolidayDay? explicitDay)
                && (!explicitDay.IsOffDay || explicitDay.Name != seed.Name)) break;
            if (names.TryGetValue(date, out string? name) && name != seed.Name) break;
            names[date] = seed.Name;
            next += direction;
        }
    }

    private static bool IsWeekend(DateOnly date) => date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

    private static HolidayYearData CreateBuiltInYear()
    {
        // 国务院办公厅关于 2026 年部分节假日安排的通知；内置基底始终可离线使用。
        // https://www.beijing.gov.cn/fuwu/bmfw/sy/jrts/202511/t20251104_4258838.html
        (int Month, int First, int Last, string Name)[] holidays =
        [
            (1, 1, 3, "元旦"), (2, 15, 23, "春节"), (4, 4, 6, "清明节"), (5, 1, 5, "劳动节"),
            (6, 19, 21, "端午节"), (9, 25, 27, "中秋节"), (10, 1, 7, "国庆节")
        ];
        DateOnly[] makeup = [new(2026, 1, 4), new(2026, 2, 14), new(2026, 2, 28), new(2026, 5, 9), new(2026, 9, 20), new(2026, 10, 10)];
        var days = new List<HolidayDay>();
        foreach (var holiday in holidays)
            for (int day = holiday.First; day <= holiday.Last; day++)
                days.Add(new(holiday.Name, new(2026, holiday.Month, day), true));
        days.AddRange(makeup.Select(date => new HolidayDay("调休补班", date, false)));
        return HolidayYearData.Parse(JsonSerializer.Serialize(new
        {
            year = 2026,
            papers = new[] { "https://www.beijing.gov.cn/fuwu/bmfw/sy/jrts/202511/t20251104_4258838.html" },
            days = days.Select(day => new { name = day.Name, date = day.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), isOffDay = day.IsOffDay })
        }));
    }
}
