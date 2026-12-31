using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ToolsBox.Core.WorkCountdown;

public sealed record HolidayDay(string Name, DateOnly Date, bool IsOffDay);

/// <summary>A validated annual document in the holiday-cn JSON format. Source URLs are metadata only.</summary>
public sealed class HolidayYearData
{
    public const int MaximumUtf8Bytes = 256 * 1024;
    public int Year { get; }
    public IReadOnlyList<string> Papers { get; }
    public IReadOnlyList<HolidayDay> Days { get; }

    private HolidayYearData(int year, List<string> papers, List<HolidayDay> days)
    {
        Year = year;
        Papers = Array.AsReadOnly(papers.ToArray());
        Days = Array.AsReadOnly(days.OrderBy(day => day.Date).ToArray());
    }

    public static HolidayYearData Parse(string json, int? expectedYear = null)
    {
        if (string.IsNullOrWhiteSpace(json) || Encoding.UTF8.GetByteCount(json) > MaximumUtf8Bytes)
            throw new InvalidDataException("日历文件为空或超过 256 KiB。");
        try
        {
            using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("日历 JSON 必须是对象。");
            JsonElement yearElement = Required(root, "year");
            if (!yearElement.TryGetInt32(out int year) || year is < 1900 or > 9998)
                throw new InvalidDataException("日历年份必须是 1900—9998 之间的整数。");
            if (expectedYear.HasValue && expectedYear.Value != year)
                throw new InvalidDataException($"文件年份为 {year}，与所选 {expectedYear.Value} 年不符。");

            JsonElement papersElement = Required(root, "papers");
            if (papersElement.ValueKind != JsonValueKind.Array || papersElement.GetArrayLength() is < 1 or > 32)
                throw new InvalidDataException("日历必须包含 1—32 个公告来源网址。");
            var papers = new List<string>();
            foreach (JsonElement item in papersElement.EnumerateArray())
            {
                string? value = item.ValueKind == JsonValueKind.String ? item.GetString() : null;
                if (value is null || value.Length > 2048 || value.Any(char.IsControl)
                    || !Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps
                    || string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo))
                    throw new InvalidDataException("公告来源必须是有效的 HTTPS 网址。");
                papers.Add(value);
            }

            JsonElement daysElement = Required(root, "days");
            if (daysElement.ValueKind != JsonValueKind.Array || daysElement.GetArrayLength() is < 1 or > 800)
                throw new InvalidDataException("日历日期记录必须为 1—800 条。");
            var days = new List<HolidayDay>();
            var seenDates = new HashSet<DateOnly>();
            foreach (JsonElement item in daysElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("每条日历记录必须是对象。");
                JsonElement nameElement = Required(item, "name");
                string? name = nameElement.ValueKind == JsonValueKind.String ? nameElement.GetString() : null;
                if (string.IsNullOrWhiteSpace(name) || name.Length > 40 || name.Any(char.IsControl))
                    throw new InvalidDataException("节日名称必须为 1—40 字且不能包含控制字符。");
                JsonElement dateElement = Required(item, "date");
                string? dateText = dateElement.ValueKind == JsonValueKind.String ? dateElement.GetString() : null;
                if (dateText?.Length != 10 || !DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out DateOnly date)
                    || !(date.Year == year || date.Year == year - 1 && date.Month == 12
                        || date.Year == year + 1 && date.Month == 1))
                    throw new InvalidDataException("日期须为 yyyy-MM-dd，且属于本年度、前一年 12 月或次年 1 月。");
                if (!seenDates.Add(date))
                    throw new InvalidDataException($"日历中重复出现日期 {date:yyyy-MM-dd}。");
                JsonElement offElement = Required(item, "isOffDay");
                if (offElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new InvalidDataException("isOffDay 必须是布尔值。");
                days.Add(new HolidayDay(name, date, offElement.GetBoolean()));
            }
            if (!days.Any(day => day.IsOffDay))
                throw new InvalidDataException("年度日历至少需要一条休假记录。");
            var data = new HolidayYearData(year, papers, days);
            if (Encoding.UTF8.GetByteCount(data.ToJson()) > MaximumUtf8Bytes)
                throw new InvalidDataException("规范化后的日历超过 256 KiB，请精简来源或日期记录。");
            return data;
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("日历 JSON 格式不正确。", error);
        }
        catch (InvalidOperationException error)
        {
            throw new InvalidDataException("日历字段类型不正确。", error);
        }
    }

    public string ToJson() => JsonSerializer.Serialize(new
    {
        year = Year,
        papers = Papers,
        days = Days.Select(day => new { name = day.Name, date = day.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), isOffDay = day.IsOffDay })
    }, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    private static JsonElement Required(JsonElement element, string name)
    {
        JsonElement result = default;
        int count = 0;
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!property.NameEquals(name)) continue;
            result = property.Value;
            count++;
        }
        if (count != 1) throw new InvalidDataException($"日历字段 {name} 缺失或重复。");
        return result;
    }
}
