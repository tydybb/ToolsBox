using System.IO;
using System.Windows.Threading;
using ToolsBox.Core.WorkCountdown;

namespace ToolsBox.App.HolidayCalendar;

/// <summary>One local calendar snapshot per process. Polling never contacts the network.</summary>
internal static class HolidayCalendarRuntime
{
    private static readonly Lazy<HolidayCalendarService> Shared = new(() => new HolidayCalendarService(apply: Apply));
    private static DispatcherTimer? _timer;
    public static IHolidayCalendarService Service => Shared.Value;
    public static event EventHandler? Changed;

    private static void Apply(WorkCalendarSnapshot calendar)
    {
        ChinaWorkCalendar.Apply(calendar);
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void Start()
    {
        RefreshLocal();
        if (_timer is not null) return;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(5) };
        _timer.Tick += OnTick;
        _timer.Start();
    }

    private static void OnTick(object? sender, EventArgs args) => RefreshLocal();

    public static void RefreshLocal()
    {
        try { Service.LoadLocal(); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        { /* Keep this process's last valid immutable snapshot; the panel exposes file warnings. */ }
    }

    public static void Stop()
    {
        if (_timer is null) return;
        _timer.Stop();
        _timer.Tick -= OnTick;
        _timer = null;
    }
}
