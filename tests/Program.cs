using TokenLens;
using System.Text;
using System.Text.Json;
var n = 0;
var fail = 0;
void Verify(bool ok,string note)
{
    n++;
    if(!ok){ fail++; Console.WriteLine("FAIL "+note); }
}
var now=DateTimeOffset.Parse("2026-11-17T17:30:00+08:00");
long t=now.ToUnixTimeMilliseconds(), reset=t+86400000, min=60000;
string Row(long ts,long cum,long last,double used,long when) => JsonSerializer.Serialize(new {
    timestamp=DateTimeOffset.FromUnixTimeMilliseconds(ts),type="event_msg",
    payload=new {type="token_count", info=new {
        total_token_usage=new {total_tokens=cum,cached_input_tokens=cum/2},
        last_token_usage=new {total_tokens=last,cached_input_tokens=last/2},
        model_context_window=258400
    },rate_limits=new {limit_id="codex",primary=new {window_minutes=10080,used_percent=used,resets_at=when/1000}}}
})+"\n";
Session s = new();
void Push(long at,long cum,long last,double used) => s.Parse(Encoding.UTF8.GetBytes(Row(at,cum,last,used,reset)));
Push(t-60*min,12300,300,1);
Push(t-59*min,12400,100,2);
Push(t-10*min,12600,200,3);
Push(t-8*min,12600,200,3);
Push(t-7*min,400,100,4);
Push(t-6*min,600,200,5);
Push(t,900,300,6);
Push(t+1,1000,100,7);
var r=Report.Build([s],now);
Verify(r.Lifetime==1200 && r.Today==1200 && r.Week==1200,"inherited first, dedup, rollback, future exclusion");
Verify(r.Cached==600,"cached-input subset");
Verify(r.Hour==900 && r.Ten==600,"half-open times");
Verify(r.Bars.Sum()==r.Hour && r.Bars[0]==100 && r.Bars[29]==300,"graph bins");
Verify(r.Used==6 && r.Left==94,"quota percentages");
Verify(r.CalibrationPoints==4 && r.CalibrationTokens==800 && r.Remaining==18800,"calibration");
Verify(r.Minutes10==18800*10.0/600 && r.Minutes60==18800*60.0/900,"ETAs");
var qt = new Session();
qt.Points.Add(new(t-5*min,100,0,reset,20));
qt.Points.Add(new(t-4*min,40,0,reset+3000,19));
Verify(Report.Build([qt],now).Used==20,"jitter + transient rollback");
qt.Points.Add(new(t-3*min,0,0,reset,100));
var full=Report.Build([qt],now);
Verify(full.Remaining==0 && full.Minutes10==0 && full.Minutes60==0,"fully exhausted");
var stale=Report.Build([qt],now.AddDays(1));
Verify(stale.Used==null && stale.Remaining==null && stale.Minutes10==null,"expired without new readings");
qt.Points.Add(new(reset+60000,11,0,reset+7*86400000,0));
var fresh=Report.Build([qt],now.AddDays(1).AddMinutes(2));
Verify(fresh.Used==0 && fresh.Week==11 && fresh.Remaining==null,"new reset window");
qt.Points.Add(new(reset+120000,20,0,reset+7*86400000,1));
var slow=Report.Build([qt],now.AddDays(1).AddHours(2));
Verify(slow.Week==31 && slow.Remaining==31*99 && slow.Minutes10==null && slow.Minutes60==null,"weekly fallback and idle");
var nested=Path.Combine(Directory.GetCurrentDirectory(),"fixtures",Guid.NewGuid().ToString("N"));
var sess=Path.Combine(nested,"sessions","2026","11","10");
var arch=Path.Combine(nested,"archived_sessions");
var cache=Path.Combine(nested,"cache");
Directory.CreateDirectory(sess);
Directory.CreateDirectory(arch);
string Name() => "rollout-2026-11-17T17-30-00-"+Guid.NewGuid()+".jsonl";
var a=Path.Combine(sess,Name());
var b=Path.Combine(arch,Name());
var current=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()-30000;
var nextReset=current+86400000;
var row1=Row(current,500,100,8,nextReset);
var row2=Row(current+500,700,200,9,nextReset);
var row3=Row(current+800,800,100,10,nextReset);
File.WriteAllText(a,new string('x',524286)+"\n"+row1+row2[..100]);
File.WriteAllText(b,Row(current,77,77,8,nextReset));
var meter=new Meter(nested,cache);
var partial=meter.Read();
Verify(partial.Lifetime==177 && partial.Active==2 && partial.Errors==0,"archived file + long boundary + trailing partial");
meter.Save();
Verify(File.Exists(Path.Combine(cache,"counter.bin")),"binary cache created");
meter=new Meter(nested,cache);
Verify(meter.Read().Lifetime==177,"cache reload");
File.AppendAllText(a,row2[100..]+row3+row3);
Verify(meter.Read().Lifetime==477,"cache restored then append full and duplicate");
Verify(meter.Read().Lifetime==477,"idempotent reopen");
meter.Save();
File.Copy(a,Path.Combine(arch,Path.GetFileName(a)));
var reopened=new Meter(nested,cache).Read();
Verify(reopened.Lifetime==477 && reopened.Files==2,"duplicate file archived");
File.WriteAllText(a,row1);
Verify(new Meter(nested,cache).Read().Lifetime==177,"truncation");
long goal=t+1800000, sched=goal+6*86400000, freshWeek=goal+7*86400000;
var w=new Watch();
ResetChecks.Run(Verify);
Verify(!w.IsScheduled(),"no hard-coded deadline");
Verify(w.CheckDeadline(goal)==Alarm.None,"no deadline alert without a schedule");
w.Schedule(goal,t);
Verify(w.IsScheduled() && w.Target==goal,"scheduled by local setting");
Verify(w.Countdown(goal-500).Value=="00:00:01"&&w.Countdown(goal).Value=="00:00:00"&&w.Countdown(goal+18000).Value=="00:00:18"&&w.Restored==0,"count up with no false reset");
Verify(w.Observe(goal-80000,18,sched,true)==Alarm.None,"baseline");
Verify(w.Observe(goal-70000,17,sched+1000,false)==Alarm.None&&w.Used==18,"no alert for jitter");
Verify(w.Observe(goal-60000,0,freshWeek-60000,false)==Alarm.Restored&&w.Countdown(goal).Label.Contains("提前"),"early reset");
Verify(w.CheckDeadline(goal+1)==Alarm.None,"early reset cancels the deadline notice");
Verify(w.Observe(goal-59000,19,sched,false)==Alarm.None&&w.Used==0,"ignore stale snapshot");
Verify(w.Observe(goal-50000,0,freshWeek-60000,true)==Alarm.None,"no duplicate reset");
w=new();
w.Schedule(goal,t);
w.Observe(goal-1000,97,sched,true);
Verify(w.CheckDeadline(goal-1)==Alarm.None && w.CheckDeadline(goal)==Alarm.Due,"deadline fires on the scheduled second");
Verify(w.IsScheduled() && w.Used==97 && w.Restored==0 && w.Reset==sched,"deadline cannot replenish or shift quota");
Verify(w.CheckDeadline(goal+1)==Alarm.None,"deadline only once");
w.Save(cache);w=Watch.Load(cache);
Verify(w.CheckDeadline(goal+10000)==Alarm.None && w.IsScheduled(),"deadline remains acknowledged on relaunch");
Verify(w.Observe(goal+20000,100,sched,false)==Alarm.Empty,"exhausted");
Verify(w.Observe(goal+30000,100,sched,true)==Alarm.None,"single alert");
w.Save(cache);w=Watch.Load(cache);
Verify(w.Observe(goal+31000,100,sched,true)==Alarm.None&&w.Empty,"dedup across reopen");
Verify(w.Observe(goal+40000,0,0,true)==Alarm.Restored&&w.Countdown(goal+42000).Label=="已检测到重置","late reset with null date");
Verify(w.Observe(goal+41000,100,sched,false)==Alarm.None&&w.Used==0,"stale after no date");
Verify(w.Observe(goal+50000,0,freshWeek+50000,true)==Alarm.None&&w.Reset==freshWeek+50000,"period starts after refresh");
Verify(w.Observe(goal+6000000,100,freshWeek+50000,true)==Alarm.Empty,"re-arm on new period");
Verify(w.Observe(goal+6001000,0,freshWeek+50000,true)==Alarm.Restored,"reset with unchanged date");

w.Schedule(goal+10*86400000L,goal+6002000);
Verify(w.IsScheduled(),"a new target can follow an actual reset");
w.Save(cache); w=Watch.Load(cache);
Verify(w.IsScheduled() && w.Target==goal+10*86400000L,"scheduled target survives relaunch");
Verify(w.CheckDeadline(w.Target+10000)==Alarm.Due,"new schedule is rearmed and can fire after sleep");
w.Schedule(0,goal+6003000);
Verify(w.CheckDeadline(goal+11*86400000L)==Alarm.None,"clearing cancels notification");
Verify(!w.IsScheduled()&&w.Target==0,"clear target");
// Simulate a cycle that restarted 30 minutes ago, independent of local midnight.
long cycleStart=t-30*min, cycleEnd=cycleStart+7*86400000L;
long dayStart=new DateTimeOffset(now.Date,now.Offset).ToUnixTimeMilliseconds();
var map=new Projects(nested);
map.AddRoot(@"C:\src","tree","Tree");
map.AddRoot(@"C:\src\app","app","App");
map.AddRoot(@"D:\linked","app","App");
var grouped=new Dictionary<Guid,Session>();
Guid AddSession(string? path,Guid parent,params (long at,long count)[] points)
{
    var id=Guid.NewGuid();
    var f=grouped[id]=new Session();
    if(path!=null)map.AddThread(id,path,parent,parent!=Guid.Empty);
    foreach(var (at,count) in points)
        f.Points.Add(new(at,count,0,at<cycleStart?cycleStart:cycleEnd,at<cycleStart?99:2));
    return id;
}
var mainId=AddSession(@"\\?\C:\src\app\work",default,(t-70*min,2),(t-45*min,3),(cycleStart,5),(t-10*min,7),(t-min,11));
var otherRoot=AddSession("D:/linked/",default,(t-5*min,13));
map.AddThread(mainId,@"\\?\C:\src\app\work",default,false,"Build");
map.AddThread(otherRoot,"D:/linked/",default,false,"Build");
var agent=AddSession(@"C:\src\other",mainId,(t-4*min,17));
var nestedAgent=AddSession(@"D:\scratch",agent,(t-3*min,19));
var sibling=AddSession(@"C:\src\apple",default,(t-2*min,23));
var plain=AddSession(@"F:\Tool",default,(t-10*min,29));
var caseOnly=AddSession("f:/TOOL/",default,(t-min,31));
var sameName=AddSession(@"G:\Tool",default,(t-min,37));
AddSession(null,default,(t-20*min,41));
AddSession(@"E:\Early",default,(dayStart-1,47),(dayStart,43),(t+1,53));
map.Bind(grouped,new Dictionary<Guid,FileInfo>());
Verify(grouped[mainId].Project.Name=="App" && grouped[sibling].Project.Name=="Tree","project longest root with directory boundary");
Verify(grouped[otherRoot].Project.Key==grouped[mainId].Project.Key,"separate roots share a project id");
Verify(grouped[agent].Project==grouped[mainId].Project && grouped[nestedAgent].Project==grouped[mainId].Project,"child and grandchild belong to parent");
Verify(grouped[plain].Project==grouped[caseOnly].Project && grouped[plain].Project.Key!=grouped[sameName].Project.Key,"case insensitive folders, distinct equal leaf names");
var groupedReport=Report.Build(grouped.Values,now);
var rows=groupedReport.Projects;
Verify(groupedReport.Today==281 && groupedReport.Week==233 && groupedReport.Hour==236 && groupedReport.Ten==151,"local day, cycle and rolling windows across reset");
Verify(rows.Sum(p=>p.Today)==groupedReport.Today && rows.Sum(p=>p.Period)==groupedReport.Week &&
       rows.Sum(p=>p.Ten)==groupedReport.Ten && rows.Sum(p=>p.Hour)==groupedReport.Hour,"project reconciliation for all ranges");
Verify(rows.Contains(new ProjectUsage("App",72,60,75,77)),"inclusive reset and exclusive ten-minute cutoff");
Verify(rows.Contains(new ProjectUsage("Early",0,0,0,43)),"midnight included, yesterday and future excluded");
Verify(rows.Contains(new ProjectUsage("未归类",41,0,41,41)),"unknown directory retained");
var tools=rows.Where(p=>p.Name.StartsWith("Tool",StringComparison.OrdinalIgnoreCase)).ToArray();
Verify(rows.Count==6 && tools.Select(p=>p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()==2 &&
       tools.Select(p=>p.Today).Order().SequenceEqual(new long[]{37,60}),"same name distinct displayed rows");

// Drill-down must preserve thread identity, including when two titles are equal.
var drill=groupedReport.Conversations;
Verify(drill.Count==rows.Count && rows.All(p=>drill.ContainsKey(p.Name)),"conversation lookup uses displayed project names");
var builds=drill.GetValueOrDefault("App")??new List<ProjectUsage>();
Verify(builds.Count==2 && builds.All(c=>c.Name.StartsWith("Build")) && builds.Select(c=>c.Name).Distinct().Count()==2,
       "same-title root threads have separate labels");
Verify(builds.Any(c=>c is {Today:64,Period:59,Ten:47,Hour:62}) && builds.Any(c=>c is {Today:13,Period:13,Ten:13,Hour:13}),
       "both agent generations count toward only their root thread");
Verify(rows.All(p=>drill.TryGetValue(p.Name,out var chats) && Enumerable.Range(0,4).All(i=>chats.Sum(c=>c.Amount(i))==p.Amount(i))),
       "conversation sums equal the parent project for all four ranges");
var appTotals=rows.Single(p=>p.Name=="App");
Verify(builds.Any(c=>Math.Round(c.Today*100.0/appTotals.Today,1)==83.1 && Math.Round(c.Ten*100.0/appTotals.Ten,1)==78.3),
       "conversation shares use the selected project and time range");

// Non-thread_spawn agents can supply the parent at the payload level.
var extraId=Guid.NewGuid();
var extraFile=Path.Combine(nested,$"rollout-{extraId}.jsonl");
var header=new {type="session_meta",payload=new {id=extraId,cwd=@"C:\src\other",parent_thread_id=agent,
    source=new {subagent=new {other="review"}}}};
File.WriteAllText(extraFile,JsonSerializer.Serialize(header)+"\n");
var expanded=new Dictionary<Guid,Session>(grouped){[extraId]=new Session()};
expanded[extraId].Points.Add(new(t-min,7,0,cycleEnd,2));
map.Bind(expanded,new Dictionary<Guid,FileInfo>{[extraId]=new FileInfo(extraFile)});
Verify(expanded[extraId].Project==grouped[mainId].Project,"JSONL subagent.other follows parent_thread_id instead of cwd");
var extraReport=Report.Build(expanded.Values,now);
Verify(extraReport.Conversations.TryGetValue("App",out var augmented) && augmented.Count==2 &&
       augmented.Any(c=>c is {Today:71,Period:66,Ten:54,Hour:69}),"JSONL child contributes to original conversation");

var forecast=new ProjectUsage("Synthetic",200,5,75,300);
Verify(forecast.Forecast(3,10)==2 && forecast.Forecast(2,60)==3 && forecast.Forecast(15,60)==19 &&
       forecast.Forecast(0,10)==0,"linear project forecasts, both bases and half-up rounding");
Verify(forecast.Forecast(10,10)==forecast.Ten && forecast.Forecast(60,60)==forecast.Hour,"same duration returns measured count");
groupedReport.Sync(t,0,0,t);
Verify(groupedReport.Week==0 && groupedReport.Projects.Sum(p=>p.Period)==0 &&
       groupedReport.Projects.Sum(p=>p.Today)==281 && groupedReport.Projects.Sum(p=>p.Ten)==151 &&
       groupedReport.Projects.Sum(p=>p.Hour)==236,"live quota reset preserves daily and rolling project totals");
Verify(groupedReport.Projects.All(p=>groupedReport.Conversations.TryGetValue(p.Name,out var chats) &&
       chats.All(c=>c.Period==0) && Enumerable.Range(0,3).All(i=>chats.Sum(c=>c.Amount(i))==p.Amount(i))),
       "live reset clears conversation periods and preserves daily and rolling totals");
Console.WriteLine($"checks={n} failures={fail}");
return fail==0?0:1;
