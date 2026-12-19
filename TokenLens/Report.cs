namespace TokenLens;

internal sealed class Report
{
    public DateTimeOffset Now {get; init;}
    public int Files {get; init;}
    public int Errors {get; init;}
    public int Pending {get; init;}
    public long Lifetime {get;private set;}
    public long Today {get;private set;}
    public long Ten {get;private set;}
    public long Hour {get;private set;}
    public long Week {get;private set;}
    public long Cached {get;private set;}
    public long[] Bars {get;}=new long[30];
    public long LastEvent {get;private set;}
    public long LastQuota {get;private set;}
    public long Reset {get;private set;}
    public double? RawUsed {get;private set;}
    public double? Used {get;private set;}
    public double? Left=>Used.HasValue?100-Used.Value:null;
    public long? Remaining {get;private set;}
    public double CalibrationPoints {get;private set;}
    public long CalibrationTokens {get;private set;}
    public string Basis {get;private set;}="";
    public long Context {get;private set;}
    public long Capacity {get;private set;}
    public long ContextTime {get;private set;}
    public int Active {get;private set;}
    public List<ProjectUsage> Projects {get;private set;}=new();
    // UI-only titles and keys. Do not write them into the numeric snapshot or cache.
    internal Dictionary<string,List<ProjectUsage>> Conversations {get;}=new(StringComparer.OrdinalIgnoreCase);
    internal Dictionary<string,string> ProjectKeys {get;}=new(StringComparer.OrdinalIgnoreCase);
    void GroupProjects(List<Session> sessions,long now)
    {
        var totals=new Dictionary<string,(string Name,long Period,long Ten,long Hour,long Today)>(StringComparer.OrdinalIgnoreCase);
        var detail=new Dictionary<string,Dictionary<Guid,ProjectUsage>>(StringComparer.OrdinalIgnoreCase);
        long midnight=DayStart(Now);
        long start=Reset>now&&Reset<=now+SevenDays+2*Minute?Reset-SevenDays:long.MaxValue;
        foreach(var f in sessions)
        {
            var p=f.Project;
            long week=0,ten=0,hour=0,day=0;
            foreach(var v in f.Points)
            {
                if(v.At>now||v.Tokens<=0)continue;
                if(v.At>=start)week+=v.Tokens;
                if(v.At>=midnight)day+=v.Tokens;
                if(v.At>now-60*Minute)hour+=v.Tokens;
                if(v.At>now-10*Minute)ten+=v.Tokens;
            }
            if(week+hour+day==0)continue;
            totals.TryGetValue(p.Key,out var prev);
            totals[p.Key]=(p.Name,prev.Period+week,prev.Ten+ten,prev.Hour+hour,prev.Today+day);
            if(!detail.TryGetValue(p.Key,out var rows))detail[p.Key]=rows=new();
            var id=f.ConversationId;
            var prior=rows.GetValueOrDefault(id);
            rows[id]=new(f.ConversationName,week+(prior?.Period??0),ten+(prior?.Ten??0),
                hour+(prior?.Hour??0),day+(prior?.Today??0));
        }
        foreach(var group in totals.GroupBy(t=>t.Value.Name,StringComparer.OrdinalIgnoreCase))
        {
            int index=0;
            foreach(var entry in group.OrderBy(t=>t.Key,StringComparer.OrdinalIgnoreCase))
            {
                var v=entry.Value;
                string name=group.Count()>1?$"{v.Name} · {++index}":v.Name;
                while(Conversations.ContainsKey(name)) name+=" ·";
                Projects.Add(new(name,v.Period,v.Ten,v.Hour,v.Today));
                ProjectKeys[name]=entry.Key;
                var rows=detail[entry.Key];
                var repeated=rows.Values.GroupBy(x=>x.Name,StringComparer.OrdinalIgnoreCase)
                    .Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
                Conversations[name]=rows.Select(x=>repeated.Contains(x.Value.Name)
                    ? x.Value with {Name=x.Value.Name+" · "+x.Key.ToString("N")[^6..]} : x.Value)
                    .OrderByDescending(x=>x.Today).ThenBy(x=>x.Name).ToList();
            }
        }
        Projects=Projects.OrderByDescending(x=>x.Today).ThenByDescending(x=>x.Hour).ToList();
    }
    public double? Minutes10=>Minutes(Ten,10);
    public double? Minutes60=>Minutes(Hour,60);
    double? Minutes(long n,double window)=>Remaining==0?0:n>0 && Remaining.HasValue ? Remaining.Value*window/n:null;

    const long Minute=60000, SevenDays=10080*Minute;
    static long DayStart(DateTimeOffset t)
    {
        var zone=TimeZoneInfo.Local;
        var offset=zone.GetUtcOffset(t)==t.Offset?zone.GetUtcOffset(t.Date):t.Offset;
        return new DateTimeOffset(t.Date,offset).ToUnixTimeMilliseconds();
    }
    public static Report Build(IEnumerable<Session> sources, DateTimeOffset time,int errors=0,int pending=0)
    {
        var files=sources.ToList();
        var r=new Report{Now=time,Files=files.Count,Errors=errors,Pending=pending};
        long now=time.ToUnixTimeMilliseconds(), today=DayStart(time);
        long ten=now-10*Minute,hour=now-60*Minute;
        var recent=new List<Sample>();
        foreach(var f in files)
        {
            if(!f.IsAgent && f.ContextTime>r.ContextTime && f.ContextTime<=now)
            {
                r.Context=f.Context; r.Capacity=f.Capacity;r.ContextTime=f.ContextTime;
            }
            bool active=false;
            foreach(var p in f.Points)
            {
                if(p.At>now)continue;
                r.Lifetime+=p.Tokens;
                if(p.At<now-SevenDays-2*Minute)continue;
                recent.Add(p);
                if(p.Tokens>0)r.LastEvent=Math.Max(r.LastEvent,p.At);
                if(p.At>=today)r.Today+=p.Tokens;
                if(p.At>hour)
                {
                    r.Hour+=p.Tokens;
                    r.Bars[29-(int)((now-p.At)/(2*Minute))]+=p.Tokens;
                    if(p.At>ten){r.Ten+=p.Tokens;active|=p.Tokens>0;}
                }
                if(p.Reset>0 && p.At>=r.LastQuota && p.Used>=0)
                { r.LastQuota=p.At;r.Reset=p.Reset;r.RawUsed=p.Used; }
            }
            if(active)r.Active++;
        }
        r.GroupProjects(files,now);
        // A passed reset with no new snapshot is not 100% available by assumption.
        if(r.Reset<=now || r.Reset>now+SevenDays+2*Minute)return r;
        long start=r.Reset-SevenDays;
        Sample first=default,hourFirst=default;
        double high=-1;
        foreach(var p in recent)
        {
            if(p.At<start)continue;
            r.Week+=p.Tokens;r.Cached+=p.Cached;
            if(p.Used<0||Math.Abs(p.Reset-r.Reset)>2*Minute)continue;
            if(first.At==0||p.At<first.At)first=p;
            if(p.At>hour && (hourFirst.At==0||p.At<hourFirst.At))hourFirst=p;
            // Concurrent threads can briefly replay a lower, older reading.
            high=Math.Max(high,p.Used);
        }
        if(high<0)return r;
        r.Used=high;
        if(high>=100){r.Remaining=0;return r;}
        // Prefer the recent workload mix once several quota ticks have been observed.
        // When the window is quiet, use a larger sample from the current reset period.
        long from;
        if(hourFirst.At>0 && high-hourFirst.Used>=3)
        {
            from=hourFirst.At;r.CalibrationPoints=high-hourFirst.Used;r.Basis=I18n.T("近 1 小时","the last hour");
        }
        else if(first.Used<=1 && first.At-start<60*Minute)
        {
            from=start-1;r.CalibrationPoints=high;r.Basis=I18n.T("本周期","this week");
        }
        else
        {
            from=first.At;r.CalibrationPoints=high-first.Used;r.Basis=I18n.T("周期内已记录时段","the recorded part of this week");
        }
        r.CalibrationTokens=recent.Where(p=>p.At>from&&p.At<=r.LastQuota).Sum(p=>p.Tokens);
        if(r.CalibrationPoints>=1 && r.CalibrationTokens>0)
            r.Remaining=(long)Math.Round(r.CalibrationTokens*(100-high)/r.CalibrationPoints);
        return r;
    }

    public void Sync(long at, double used, long reset, long renewed)
    {
        long now=Now.ToUnixTimeMilliseconds();
        if(used<0 || (reset<=now && (used!=0||reset!=0)))return;
        if(Reset==0 || reset==0 || Math.Abs(reset-Reset)>120000 || (renewed>0 && renewed>LastQuota))
        {
            Week=Cached=0;
            Projects=Projects.Select(p=>p with{Period=0}).ToList();
            foreach(var rows in Conversations.Values)
                for(int i=0;i<rows.Count;i++)rows[i]=rows[i] with{Period=0};
            CalibrationPoints=0;CalibrationTokens=0;Remaining=null;
        }
        else if(Used.HasValue && Used!=used)
        {
            CalibrationPoints=Math.Max(0,CalibrationPoints+used-Used.Value);
            Remaining=CalibrationPoints>=1 && CalibrationTokens>0
                ? (long)Math.Round(CalibrationTokens*(100-used)/CalibrationPoints) : null;
        }
        if(used>=100)Remaining=0;
        if(used==0)Remaining=null;
        Reset=reset; Used=used; LastQuota=at;
    }
}
