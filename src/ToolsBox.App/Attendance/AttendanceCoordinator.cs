using System.Globalization;
using ToolsBox.Core.Attendance;

namespace ToolsBox.App.Attendance;

public sealed class AttendanceCoordinator
{
    private readonly AttendanceStore _store;
    private readonly Func<AttendanceOptions,DateTime,Task<AttendanceStatus>> _read;
    private readonly Func<string?,DateTime,bool,Task<DingTalkReadResult>>? _readDingTalk;
    private readonly Func<DateTime> _now;
    private readonly AttendancePolicy _policy = new();
    private bool _busy;
    public event EventHandler? ReminderDue;
    public AttendanceCoordinator(AttendanceStore store, Func<AttendanceOptions,DateTime,Task<AttendanceStatus>> read, Func<DateTime>? now=null,
        Func<string?,DateTime,bool,Task<DingTalkReadResult>>? readDingTalk=null)
    {
        _store=store;_read=read;_now=now??(()=>DateTime.Now);_readDingTalk=readDingTalk;
        var snapshot=store.LoadSnapshot();
        _policy.LastReminder=snapshot?.LastReminder;
        _policy.FinalReminderDate=snapshot?.FinalReminderDate;
    }
    public async Task CheckAsync(bool unlocked,bool force=false,Func<bool>? stillUnlocked=null)
    {
        var options=_store.LoadOptions();DateTime now=_now();var today=DateOnly.FromDateTime(now);
        var previous=_store.LoadSnapshot();
        bool manual=options.CheckRequestedAt is DateTime request && request.Date==now.Date && previous?.CompletedRequest!=request;
        bool online=options.PreferDingTalk && _readDingTalk is not null;
        bool confirmed=options.ManualConfirmedOn==today || IsConfirmed(previous,options,now);
        if(!manual && !online && confirmed)return;
        if(_busy)
        {
            if(options.Enabled && options.IsWorkday(today) && unlocked && stillUnlocked?.Invoke()!=false && !IsConfirmed(previous,options,now) && now.Hour==9 && now.Minute==25 && _policy.TryRemind(now,options.ManualConfirmedOn))
            {
                _store.SaveSnapshot(new(now,null,options.AccountDirectory,"尚未确认今日打卡，读取仍在进行，请检查钉钉。",_policy.LastReminder,_policy.FinalReminderDate));
                ReminderDue?.Invoke(this,EventArgs.Empty);
            }
            return;
        }
        if(manual ? !options.Enabled || !unlocked : !_policy.TryBeginCheck(now,options.Enabled,options.IsWorkday(today),unlocked,force,online))return;
        _busy=true;
        try
        {
            bool authorize=manual && options.DingTalkLoginRequestedAt==options.CheckRequestedAt;
            var read=online ? await _readDingTalk!(options.DingTalkProfile,now,authorize) : null;
            var punches=read?.Punches;
            AttendanceStatus? result=null;
            if(punches is null && (manual || (!confirmed && now.TimeOfDay<=new TimeSpan(9,30,0))))
            {
                try { result=await _read(options,now); }
                catch(Exception) { result=AttendanceStatus.Failure("本地读取失败，请检查钉钉或手动确认。"); }
            }
            var current=_store.LoadOptions();DateTime completed=_now();
            if(!current.Enabled || current.AccountDirectory!=options.AccountDirectory || completed.Date!=now.Date ||
                current.PreferDingTalk!=options.PreferDingTalk || current.DingTalkProfile!=options.DingTalkProfile ||
                (!manual && (!current.IsWorkday(today) || (!online && current.ManualConfirmedOn==today))) || stillUnlocked?.Invoke()==false)return;
            if(punches is not null && current.DingTalkProfile!=punches.Profile)
            {
                current=current with { DingTalkProfile=punches.Profile, HandledClockIn=null };
                _store.Update(o=>o with {DingTalkProfile=punches.Profile, HandledClockIn=null});
            }
            DateTime? clockIn=punches?.ClockInAt;
            if(result is {Obtained:true,ClockedIn:true} && TimeOnly.TryParseExact(result.ClockInTime,["HH:mm","H:mm","HH:mm:ss"],CultureInfo.InvariantCulture,DateTimeStyles.None,out var time))
            {
                DateTime actual=now.Date.Add(time.ToTimeSpan());
                if(actual<=completed)clockIn=actual;
            }
            bool freshlyConfirmed=clockIn is not null;
            var latest=_store.LoadSnapshot();
            if(clockIn is null && IsConfirmed(latest,current,completed))clockIn=latest!.ClockInAt;
            bool remind=!manual && clockIn is null && _policy.TryRemind(completed,current.ManualConfirmedOn);
            string message;
            if(punches is not null)
            {
                string start=punches.ClockInAt?.ToString("HH:mm:ss") ?? (clockIn is null ? "暂无有效卡" : $"{clockIn:HH:mm}（保留上次结果）");
                string end=punches.ClockOutAt?.ToString("HH:mm:ss") ?? "暂无有效卡";
                message=$"钉钉考勤 · 上班 {start} · 最晚有效下班 {end}";
            }
            else
            {
                message=online ? $"{read!.Error} 沿用本地读取。 " : "";
                message+=clockIn is DateTime at ? freshlyConfirmed ? $"已读取本地上班打卡：{at:HH:mm}（辅助识别）" :
                    $"本次读取未确认今日打卡，保留此前确认的上班打卡：{at:HH:mm}（辅助识别）。" :
                    "尚未确认今日打卡，请检查钉钉。";
                if(!string.IsNullOrWhiteSpace(result?.Error))message+=" "+result.Error;
            }
            _store.SaveSnapshot(new(completed,clockIn,options.AccountDirectory,message,_policy.LastReminder,_policy.FinalReminderDate,
                manual ? options.CheckRequestedAt : latest?.CompletedRequest,punches));
            if(remind)ReminderDue?.Invoke(this,EventArgs.Empty);
        }
        finally { _busy=false; }
    }
    public static bool IsCurrent(AttendanceSnapshot? snapshot,AttendanceOptions options,DateTime now) =>
        snapshot is not null && snapshot.CheckedAt.Date==now.Date && snapshot.CheckedAt<=now && snapshot.AccountDirectory==options.AccountDirectory &&
        (snapshot.Punches is null || (options.PreferDingTalk && snapshot.Punches.Profile==options.DingTalkProfile));

    public static bool IsConfirmed(AttendanceSnapshot? snapshot,AttendanceOptions options,DateTime now) =>
        IsCurrent(snapshot,options,now) && snapshot!.ClockInAt is DateTime at && at.Date==now.Date && at<=now;
}
