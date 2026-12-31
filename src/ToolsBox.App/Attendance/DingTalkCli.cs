using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace ToolsBox.App.Attendance;

public sealed record DingTalkPunches(string Profile, DateTime? ClockInAt, DateTime? ClockOutAt,
    DateTime? PreviousClockInAt, DateTime? PreviousClockOutAt);

public sealed record DingTalkReadResult(DingTalkPunches? Punches, string? Error = null);

/// <summary>Runs in the ordinary attendance host. Only the CLI handles OAuth credentials.</summary>
public static class DingTalkCli
{
    private static readonly string Executable = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "dws.exe");

    public static async Task<DingTalkReadResult> ReadAsync(string? profile, DateTime now, bool authorize)
    {
        if (!File.Exists(Executable)) return new(null, "未找到钉钉考勤组件，请先安装钉钉 CLI。");
        try
        {
            if (authorize)
            {
                if (await RunAsync(true, "auth", "login") is null)
                    return new(null, "钉钉授权未完成，请点击“授权钉钉”重试。");
                profile = null;
            }
            string? statusText = profile is null
                ? await RunAsync(false, "auth", "status", "--readonly")
                : await RunAsync(false, "--profile", profile, "auth", "status", "--readonly");
            if (statusText is null) return new(null, "无法读取钉钉登录状态，请点击“授权钉钉”重新连接。");
            using var status = JsonDocument.Parse(statusText);
            var login = status.RootElement;
            if (login.TryGetProperty("reason", out var reason) && !string.IsNullOrEmpty(reason.GetString()))
                return new(null, "无法确认钉钉登录状态，请点击“授权钉钉”重新连接。");
            if (!login.GetProperty("authenticated").GetBoolean())
                return new(null, "钉钉尚未登录或授权已过期，请点击“授权钉钉”。");
            var org = login.GetProperty("corp_id").GetString();
            var user = login.GetProperty("user_id").GetString();
            if (string.IsNullOrEmpty(org) || string.IsNullOrEmpty(user))
                return new(null, "钉钉未返回账号或企业信息，请重新授权。");
            profile ??= $"{org}:{user}";

            // The raw punch API uses midnight at the end boundary. Include the whole of today.
            string? resultText = await RunAsync(false, "--profile", profile, "attendance", "+check-record",
                "--start", now.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                "--end", now.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            if (resultText is null) return new(null, "钉钉已登录，考勤查询失败，请检查网络和企业考勤权限。");
            using var result = JsonDocument.Parse(resultText);
            var punches = ReadPunches(result.RootElement, profile, now);
            return punches is null ? new(null, "钉钉未返回完整的考勤记录。") : new(punches);
        }
        catch (OperationCanceledException)
        {
            return new(null, "钉钉操作超时，请重试。");
        }
        catch (Exception e) when (e is IOException or Win32Exception)
        {
            return new(null, "无法运行钉钉考勤组件，请检查安装位置和访问权限。");
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException
            or FormatException or ArgumentOutOfRangeException)
        {
            return new(null, "钉钉返回的数据无法解析，请检查考勤组件版本。");
        }
    }

    private static async Task<string?> RunAsync(bool interactive, params string[] arguments)
    {
        var info = new ProcessStartInfo(Executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            // dws emits UTF-8 even when a windowless Windows process defaults to code page 936.
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        if (!interactive)
        {
            info.ArgumentList.Add("--format");
            info.ArgumentList.Add("json");
            info.ArgumentList.Add("--timeout");
            info.ArgumentList.Add("8");
        }
        using var process = Process.Start(info)!;
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        using var deadline = new CancellationTokenSource(interactive ? TimeSpan.FromMinutes(3) : TimeSpan.FromSeconds(12));
        try { await process.WaitForExitAsync(deadline.Token); }
        catch (OperationCanceledException)
        {
            process.Kill();
            throw;
        }
        await errors;
        return process.ExitCode == 0 ? await output : null;
    }

    public static DingTalkPunches? ReadPunches(JsonElement response, string profile, DateTime now)
    {
        if (!response.GetProperty("ok").GetBoolean()) return null;
        var data = response.GetProperty("data");
        if (!data.GetProperty("complete").GetBoolean()) return null;
        DateTime? start = null, end = null, previousStart = null, previousEnd = null;
        foreach (var row in data.GetProperty("records").EnumerateArray())
        {
            if (!row.TryGetProperty("isLegal", out var legal) || legal.GetString() != "Y") continue;
            if (row.GetProperty("corpId").GetString() + ":" + row.GetProperty("userId").GetString() != profile) continue;
            var day = DateTimeOffset.FromUnixTimeMilliseconds(row.GetProperty("workDate").GetInt64()).LocalDateTime.Date;
            var time = DateTimeOffset.FromUnixTimeMilliseconds(row.GetProperty("userCheckTime").GetInt64()).LocalDateTime;
            if (time > now || time < day) continue;
            var type = row.GetProperty("checkType").GetString();
            if (day == now.Date) Include(type, time, ref start, ref end);
            else if (day == now.Date.AddDays(-1)) Include(type, time, ref previousStart, ref previousEnd);
        }
        return new(profile, start, end, previousStart, previousEnd);

        static void Include(string? type, DateTime time, ref DateTime? clockIn, ref DateTime? clockOut)
        {
            if (type == "OnDuty" && (clockIn is null || time > clockIn)) clockIn = time;
            if (type == "OffDuty" && (clockOut is null || time > clockOut)) clockOut = time;
        }
    }
}
