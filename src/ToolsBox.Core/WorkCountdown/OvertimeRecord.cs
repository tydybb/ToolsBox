using System.Text.Json.Serialization;

namespace ToolsBox.Core.WorkCountdown;

public sealed record OvertimeRecord(
    [property: JsonRequired] DateOnly WorkDate,
    [property: JsonRequired] DateTime StartedAt,
    [property: JsonRequired] DateTime? NormalEnd,
    [property: JsonRequired] DateTime FinishedAt,
    [property: JsonRequired] long OvertimeTicks,
    bool Manual = false)
{
    [JsonIgnore]
    public TimeSpan Duration => TimeSpan.FromTicks(OvertimeTicks);

    public void Validate()
    {
        if (Manual)
        {
            // Manual entries store only a date and whole hours; the times are a stable synthetic span.
            if (NormalEnd is not null
                || OvertimeTicks is < TimeSpan.TicksPerHour or > TimeSpan.TicksPerDay
                || OvertimeTicks % TimeSpan.TicksPerHour != 0
                || WorkDate != DateOnly.FromDateTime(StartedAt)
                || FinishedAt != StartedAt.AddTicks(OvertimeTicks))
                throw new InvalidDataException("手动加班记录的日期或时长无效。");
            return;
        }

        var overtimeStart = NormalEnd is { } end && end > StartedAt ? end : StartedAt;
        if (WorkDate != DateOnly.FromDateTime(StartedAt)
            || FinishedAt < StartedAt
            || NormalEnd is { } normalEnd && DateOnly.FromDateTime(normalEnd) != WorkDate
            || OvertimeTicks != CountdownCalculator.CalculateActualOvertime(overtimeStart, FinishedAt).Ticks)
            throw new InvalidDataException("加班历史记录中的日期、时间或净加班时长不一致。");
    }
}
