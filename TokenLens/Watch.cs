using System.IO;
using System.Text.Json;
using static TokenLens.I18n;
namespace TokenLens;

internal enum Alarm { None, Restored, Empty, Due }
internal sealed class Watch
{
    public long Target {get;set;}
    public long ArmedAt {get;set;}
    public bool DueNotified {get;set;}
    public void Schedule(long ms,long now)
    {
        if(ms<0||ms>0&&ms<=now)throw new ArgumentOutOfRangeException(nameof(ms));
        if(Target!=ms)DueNotified=false;
        Target=ms;ArmedAt=ms==0?0:now;
    }
    public bool IsScheduled()=>Target>0 && ArmedAt>0 && Restored<ArmedAt;
    // Passing the estimated time says nothing about the account's actual quota.
    // Keep the schedule armed until Observe sees a real reset.
    public Alarm CheckDeadline(long now)
    {
        if(!IsScheduled()||DueNotified||now<Target)return Alarm.None;
        DueNotified=true;
        return Alarm.Due;
    }
    public long At {get;set;}
    public long Reset {get;set;}
    public long OldReset {get;set;}
    public double Used {get;set;}=-1;
    public long Restored {get;set;}
    public long LastServer {get;set;}
    public long? Expires {get;set;}
    public int? Count {get;set;}
    public bool Empty {get;set;}
    public static Watch Load(string folder)
    {
        try{return JsonSerializer.Deserialize<Watch>(File.ReadAllText(Path.Combine(folder,"watch.json")))??new();}
        catch{return new();}
    }
    public bool Save(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            string file=Path.Combine(folder,"watch.json");
            File.WriteAllText(file+".tmp",JsonSerializer.Serialize(this));
            File.Move(file+".tmp",file,true);
            return true;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) {return false;}
    }
    public static DateTimeOffset Local(long ms)=>DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime();

    public (string Label,string Value) Countdown(long now)
    {
        if(!IsScheduled())return Restored>0
            ? (ArmedAt>0 && Restored<Target?T("已提前重置","Reset early"):T("已检测到重置","Reset detected"),Local(Restored).ToString("MM/dd HH:mm:ss"))
            : (T("未设置","Not set"),"—");
        long seconds=(Math.Abs(Target-now)+(now<Target?999:0))/1000;
        string text=$"{seconds/3600:D2}:{seconds/60%60:D2}:{seconds%60:D2}";
        return (now<Target?T("Tibo 预计重置","Tibo ETA"):T("等待重置 · 已过","Overdue by"),text);
    }
    public int PollSeconds(long now)
    {
        if(Used>=95 && !Empty || (IsScheduled() && now>=Target-1800000 && now<Target+3600000))return 10;
        return 30;
    }
    public Alarm Observe(long at,double used,long reset,bool server)
    {
        if(used<0||used>100||at<=0||!double.IsFinite(used))return Alarm.None;
        if(server)LastServer=Math.Max(LastServer,at);
        if(at<=At)return Alarm.None;
        // Ignore a delayed report from the period preceding a confirmed reset.
        if(Restored>0 && OldReset>0 && Math.Abs(reset-OldReset)<=120000 &&
           (!server || at-Restored<120000 && used>Used+5) &&
           (Reset==0 || Math.Abs(Reset-OldReset)>120000))return Alarm.None;
        bool shifted=Reset!=0 && reset!=0 && Math.Abs(Reset-reset)>120000;
        bool restored=Used>0 && ((shifted && used<Used && (used<=2||Used-used>=3))
             || (used<=2 && Used-used>=4)
             || (server && used==0 && (Used>=2||reset==0||shifted)));
        // Some API responses briefly report 100% available with no next window.
        if(!server && Reset==0 && Restored>0 && reset>0 && reset<Restored+604800000-120000 && used>5)return Alarm.None;
        if(!server && shifted && reset<Reset && !restored)return Alarm.None;
        if(!server && Restored>0 && at-Restored<120000 && used>Used+10 && !shifted)return Alarm.None;
        if(!server && shifted && !restored && used>Used+10 && Restored>0)return Alarm.None;
        At=at;
        if(restored)
        {
            OldReset=Reset;Restored=at;Used=used;Reset=reset;Empty=false;
            return Alarm.Restored;
        }
        if(!shifted && Used>=0 && used<Used)used=Used;
        if(reset!=0 || used==0)Reset=reset;
        Used=used;
        if(used>=100 && !Empty){Empty=true;return Alarm.Empty;}
        return Alarm.None;
    }
}
