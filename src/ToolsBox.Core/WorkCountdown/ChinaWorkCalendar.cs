namespace ToolsBox.Core.WorkCountdown;

/// <param name="Name">假期名称，如“国庆节”。</param>
/// <param name="Start">假期第一天（含）。</param>
/// <param name="End">假期最后一天（含）。</param>
public readonly record struct HolidaySpan(string Name, DateOnly Start, DateOnly End);

public static class ChinaWorkCalendar
{
    private static WorkCalendarSnapshot _current = WorkCalendarSnapshot.BuiltIn;
    public static WorkCalendarSnapshot Current => Volatile.Read(ref _current);
    public static void Apply(WorkCalendarSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Volatile.Write(ref _current, snapshot);
    }

    public static DayClassification GetDay(DateOnly date) => Current.GetDay(date);

    /// <summary>指定日期正落在哪个法定假期内；不是假期或年份无数据返回 null。</summary>
    public static HolidaySpan? GetHolidayAt(DateOnly date) => Current.GetHolidayAt(date);

    /// <summary>指定日期之后（Start 严格大于当天）最近开始的假期；可跨已加载年份查询。</summary>
    public static HolidaySpan? NextHolidayAfter(DateOnly date) => Current.NextHolidayAfter(date);

    /// <summary>是否为国务院安排的调休补班日。</summary>
    public static bool IsMakeupWorkday(DateOnly date) => Current.IsMakeupWorkday(date);
}
