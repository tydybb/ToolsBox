using System.Text;
using System.Text.Json;
using ToolsBox.Core.WorkCountdown;

namespace ToolsBox.Core.Tests.WorkCountdown;

public sealed class HolidayCalendarDataTests
{
    [Fact]
    public void Parse_RoundTripsSourceFormatWithoutFollowingMetadataUrls()
    {
        string json = """
            {"$schema":"https://example.invalid/never-open","year":2027,
             "papers":["https://www.gov.cn/example"],"days":[
               {"name":"元旦","date":"2027-01-01","isOffDay":true},
               {"name":"元旦","date":"2027-01-02","isOffDay":false}]}
            """;

        HolidayYearData data = HolidayYearData.Parse(json, 2027);
        HolidayYearData copy = HolidayYearData.Parse(data.ToJson(), 2027);

        Assert.Equal(2027, copy.Year);
        Assert.Equal(new[] { "https://www.gov.cn/example" }, copy.Papers);
        Assert.Equal(new[] { new HolidayDay("元旦", new(2027, 1, 1), true), new HolidayDay("元旦", new(2027, 1, 2), false) }, copy.Days);
    }

    [Theory]
    [MemberData(nameof(InvalidDocuments))]
    public void Parse_RejectsInvalidDocumentsBeforeTheyCanReplaceAnExistingYear(string json)
        => Assert.Throws<InvalidDataException>(() => HolidayYearData.Parse(json));

    public static IEnumerable<object[]> InvalidDocuments()
    {
        yield return ["null"];
        yield return ["[]"];
        yield return ["{"];
        yield return ["{}"];
        yield return [ValidJson().Replace("\"year\":2027", "\"year\":\"2027\"")];
        yield return [ValidJson().Replace("\"year\":2027", "\"year\":2027.5")];
        yield return [ValidJson(1899)];
        yield return [ValidJson(9999)];
        yield return [ValidJson().Replace("\"papers\":[\"https://www.gov.cn/example\"]", "\"papers\":[]")];
        yield return [ValidJson().Replace("https://www.gov.cn/example", "http://www.gov.cn/example")];
        yield return [ValidJson().Replace("https://www.gov.cn/example", "not a URL")];
        yield return [ValidJson().Replace("\"days\":[", "\"days\":{\"unexpected\":[")];
        yield return ["{\"year\":2027,\"papers\":[\"https://www.gov.cn/example\"],\"days\":[]}"];
        yield return [DayJson("{\"name\":\"元旦\",\"date\":\"2027-01-01\"}")];
        yield return [DayJson("{\"name\":\"元旦\",\"date\":\"2027-01-01\",\"isOffDay\":\"true\"}")];
        yield return [DayJson("{\"date\":\"2027-01-01\",\"isOffDay\":true}")];
        yield return [DayJson("{\"name\":\"元旦\",\"date\":\"2027-1-1\",\"isOffDay\":true}")];
        yield return [DayJson("{\"name\":\"元旦\",\"date\":\"2027-02-29\",\"isOffDay\":true}")];
        yield return [DayJson("{\"name\":\"元旦\",\"date\":\"2026-11-30\",\"isOffDay\":true}")];
        yield return [DayJson("{\"name\":\"元旦\",\"date\":\"2028-02-01\",\"isOffDay\":true}")];
        yield return [ValidJson().Replace("元旦", "")];
        yield return [ValidJson().Replace("元旦", new string('假', 41))];
        yield return [ValidJson().Replace("元旦", "元旦\\n")];
        yield return [DayJson("{\"name\":\"元旦\",\"date\":\"2027-01-01\",\"isOffDay\":false}")];
        yield return [DayJson("{\"name\":\"元旦\",\"date\":\"2027-01-01\",\"isOffDay\":true},{\"name\":\"元旦\",\"date\":\"2027-01-01\",\"isOffDay\":false}")];
        yield return [ValidJson().Replace("\"year\":2027", "\"year\":2027,\"year\":2028")];
    }

    [Fact]
    public void Parse_RejectsWrongExpectedYear()
        => Assert.Throws<InvalidDataException>(() => HolidayYearData.Parse(ValidJson(), 2028));

    [Fact]
    public void Parse_RejectsOversizedUtf8EvenWhenCharacterCountWouldFit()
    {
        string json = ValidJson().Replace("\"year\":2027", "\"padding\":\"" + new string('假', 90000) + "\",\"year\":2027");
        Assert.True(json.Length < 256 * 1024);
        Assert.True(Encoding.UTF8.GetByteCount(json) > 256 * 1024);
        Assert.Throws<InvalidDataException>(() => HolidayYearData.Parse(json));
    }

    [Fact]
    public void Parse_RejectsExcessiveDayRecords()
    {
        var days = Enumerable.Range(0, 801).Select(index => new { name = "假期", date = new DateOnly(2027, 1, 1).AddDays(index).ToString("yyyy-MM-dd"), isOffDay = true });
        string json = JsonSerializer.Serialize(new { year = 2027, papers = new[] { "https://www.gov.cn/example" }, days });
        Assert.Throws<InvalidDataException>(() => HolidayYearData.Parse(json));
    }

    [Fact]
    public void ParsedCollections_CannotBeMutatedThroughAnIListCast()
    {
        HolidayYearData data = HolidayYearData.Parse(ValidJson());
        Assert.Throws<NotSupportedException>(() => ((IList<string>)data.Papers)[0] = "https://example.invalid");
        Assert.Throws<NotSupportedException>(() => ((IList<HolidayDay>)data.Days).Clear());
    }

    [Fact]
    public void Snapshot_AddsNewYearAndKeepsBuiltInCalendar()
    {
        WorkCalendarSnapshot snapshot = WorkCalendarSnapshot.Create([HolidayYearData.Parse(ValidJson())]);
        Assert.Equal(new[] { 2026, 2027 }, snapshot.SupportedYears);
        Assert.Equal(DayKind.Workday, snapshot.GetDay(new(2026, 10, 10)).Kind);
        Assert.Equal(DayKind.RestDay, snapshot.GetDay(new(2027, 1, 1)).Kind);
        Assert.Equal(DayKind.Workday, snapshot.GetDay(new(2027, 1, 4)).Kind);
        Assert.Equal(DayKind.RestDay, snapshot.GetDay(new(2027, 1, 9)).Kind);
        Assert.Equal(DayKind.Unknown, snapshot.GetDay(new(2028, 1, 3)).Kind);
        Assert.Null(snapshot.GetHolidayAt(new(2028, 1, 3)));
        Assert.Null(snapshot.NextHolidayAfter(new(2025, 12, 31)));
        Assert.Throws<NotSupportedException>(() => ((IList<int>)snapshot.SupportedYears).Clear());
    }

    [Fact]
    public void Snapshot_YearOverrideReplacesRatherThanMixesTheOldYear()
    {
        HolidayYearData replacement = HolidayYearData.Parse(ValidJson(2026));
        WorkCalendarSnapshot snapshot = WorkCalendarSnapshot.Create([replacement]);
        Assert.Equal(DayKind.Workday, snapshot.GetDay(new(2026, 10, 1)).Kind);
        Assert.Equal(DayKind.RestDay, snapshot.GetDay(new(2026, 1, 4)).Kind);
        Assert.False(snapshot.IsMakeupWorkday(new(2026, 1, 4)));
        Assert.Equal(DayKind.Workday, WorkCalendarSnapshot.BuiltIn.GetDay(new(2026, 1, 4)).Kind);
    }

    [Fact]
    public void Snapshot_RejectsDuplicateYearOverrides()
    {
        HolidayYearData year = HolidayYearData.Parse(ValidJson());
        Assert.Throws<InvalidDataException>(() => WorkCalendarSnapshot.Create([year, year]));
    }

    [Fact]
    public void Snapshot_ExpandsAdjacentWeekendButDoesNotCrossAMakeupDay()
    {
        HolidayYearData year = HolidayYearData.Parse(DayJson("""
            {"name":"元旦","date":"2027-01-01","isOffDay":true},
            {"name":"元旦","date":"2027-01-03","isOffDay":false}
            """));
        WorkCalendarSnapshot snapshot = WorkCalendarSnapshot.Create([year]);
        Assert.Equal(new HolidaySpan("元旦", new(2027, 1, 1), new(2027, 1, 2)), snapshot.GetHolidayAt(new(2027, 1, 2)));
        Assert.Null(snapshot.GetHolidayAt(new(2027, 1, 3)));
        Assert.True(snapshot.IsMakeupWorkday(new(2027, 1, 3)));
        Assert.Equal(DayKind.Workday, snapshot.GetDay(new(2027, 1, 3)).Kind);
    }

    [Fact]
    public void Snapshot_JoinsCrossYearHolidayAndFindsNextYearWithoutRestart()
    {
        HolidayYearData year = HolidayYearData.Parse(DayJson("""
            {"name":"元旦","date":"2026-12-31","isOffDay":true},
            {"name":"元旦","date":"2027-01-01","isOffDay":true}
            """));
        WorkCalendarSnapshot snapshot = WorkCalendarSnapshot.Create([year]);
        var expected = new HolidaySpan("元旦", new(2026, 12, 31), new(2027, 1, 3));
        Assert.Equal(expected, snapshot.NextHolidayAfter(new(2026, 12, 30)));
        Assert.Equal(expected, snapshot.GetHolidayAt(new(2027, 1, 2)));
        Assert.Null(snapshot.NextHolidayAfter(new(2026, 12, 31)));
    }

    [Fact]
    public void Snapshot_ExplicitAdjacentYearDateDoesNotPretendTheWholeYearIsKnown()
    {
        HolidayYearData year = HolidayYearData.Parse(DayJson("""
            {"name":"元旦","date":"2026-12-31","isOffDay":true},
            {"name":"元旦","date":"2027-01-01","isOffDay":true},
            {"name":"元旦","date":"2028-01-01","isOffDay":true}
            """));
        WorkCalendarSnapshot snapshot = WorkCalendarSnapshot.Create([year]);
        Assert.Equal(DayKind.RestDay, snapshot.GetDay(new(2028, 1, 1)).Kind);
        Assert.Equal(new HolidaySpan("元旦", new(2028, 1, 1), new(2028, 1, 1)), snapshot.GetHolidayAt(new(2028, 1, 1)));
        Assert.Equal(DayKind.Unknown, snapshot.GetDay(new(2028, 1, 2)).Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Snapshot_NewerDocumentYearWinsAnExplicitCrossYearConflict(bool reverseOrder)
    {
        HolidayYearData earlier = HolidayYearData.Parse(DayJson("""
            {"name":"元旦","date":"2026-01-01","isOffDay":true},
            {"name":"元旦","date":"2027-01-02","isOffDay":false}
            """, 2026));
        HolidayYearData later = HolidayYearData.Parse(DayJson("{\"name\":\"元旦\",\"date\":\"2027-01-02\",\"isOffDay\":true}"));
        WorkCalendarSnapshot snapshot = WorkCalendarSnapshot.Create(reverseOrder ? [later, earlier] : [earlier, later]);
        Assert.Equal(DayKind.RestDay, snapshot.GetDay(new(2027, 1, 2)).Kind);
        Assert.False(snapshot.IsMakeupWorkday(new(2027, 1, 2)));
    }

    [Fact]
    public void BuiltInSnapshot_RetainsEvery2026ClassificationAndHolidaySpan()
    {
        WorkCalendarSnapshot snapshot = WorkCalendarSnapshot.Create([]);
        for (DateOnly date = new(2026, 1, 1); date.Year == 2026; date = date.AddDays(1))
        {
            Assert.Equal(ChinaWorkCalendar.GetDay(date), snapshot.GetDay(date));
            Assert.Equal(ChinaWorkCalendar.GetHolidayAt(date), snapshot.GetHolidayAt(date));
            Assert.Equal(ChinaWorkCalendar.NextHolidayAfter(date), snapshot.NextHolidayAfter(date));
            Assert.Equal(ChinaWorkCalendar.IsMakeupWorkday(date), snapshot.IsMakeupWorkday(date));
        }
        Assert.Equal(new HolidaySpan("春节", new(2026, 2, 15), new(2026, 2, 23)), snapshot.GetHolidayAt(new(2026, 2, 20)));
    }

    [Fact]
    public void HolidayMoment_UsesAnImportedYearWithoutMutatingTheGlobalCalendar()
    {
        WorkCalendarSnapshot snapshot = WorkCalendarSnapshot.Create([HolidayYearData.Parse(ValidJson())]);
        HolidayMoment during = HolidayFunCopy.Detect(new(2027, 1, 2), snapshot);
        Assert.Equal(HolidayMomentKind.DuringHoliday, during.Kind);
        Assert.Equal("元旦", during.Name);
        Assert.Equal(2, during.Days);
        Assert.Equal(1, during.DaysLeft);
        Assert.Equal(HolidayMomentKind.HolidayEve, HolidayFunCopy.Detect(new(2026, 12, 31), snapshot).Kind);
        Assert.Equal(DayKind.Unknown, ChinaWorkCalendar.GetDay(new(2027, 1, 2)).Kind);
    }

    [Fact]
    public void HolidayMoment_HandlesDateOnlyLimitsAndUnknownYears()
    {
        Assert.Equal(HolidayMomentKind.None, HolidayFunCopy.Detect(DateOnly.MinValue).Kind);
        Assert.Equal(HolidayMomentKind.None, HolidayFunCopy.Detect(DateOnly.MaxValue).Kind);
        Assert.Equal(HolidayMomentKind.None, HolidayFunCopy.Detect(new(2027, 1, 1)).Kind);
    }

    private static string ValidJson(int year = 2027) => DayJson($"{{\"name\":\"元旦\",\"date\":\"{year}-01-01\",\"isOffDay\":true}}", year);
    private static string DayJson(string days, int year = 2027) => $"{{\"year\":{year},\"papers\":[\"https://www.gov.cn/example\"],\"days\":[{days}]}}";
}
