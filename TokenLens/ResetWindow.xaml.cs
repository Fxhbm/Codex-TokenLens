using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TokenLens;

public partial class ResetWindow : Window
{
    const long Day=86400000L, Week=7*Day;
    readonly Watch watch;
    readonly Action onChange;
    readonly TextBlock[,] cells=new TextBlock[5,5];
    static readonly Brush mint=ColorBrush("#60E2BF"), muted=ColorBrush("#A8B9CE"), amber=ColorBrush("#FFCA86"),
        blue=ColorBrush("#BDD6FD"), paper=ColorBrush("#EFF6FF"), soft=ColorBrush("#1A293C");
    static SolidColorBrush ColorBrush(string hex)
    {
        var b=(SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;b.Freeze();return b;
    }
    long instant,cycle;
    bool ready;
    string? error;
    internal ResetWindow(Watch watch,Action onChange)
    {
        this.watch=watch;this.onChange=onChange;
        InitializeComponent();
        Date.Language=System.Windows.Markup.XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag);
        Date.DisplayDateStart=DateTime.Today;
        var initial=watch.IsScheduled() && watch.Target>DateTimeOffset.Now.ToUnixTimeMilliseconds()
            ? Watch.Local(watch.Target).DateTime:DateTime.Now.AddHours(1);
        Date.SelectedDate=initial.Date;
        Hours.Text=initial.Hour.ToString("D2");Mins.Text=initial.Minute.ToString("D2");
        TimeZoneLabel.Text=$"本机时间  UTC{DateTimeOffset.Now:zzz}  ·  24 小时制";
        for(int i=0;i<5;i++)
        {
            var row=new Grid{Height=28,Background=i is 1 or 4?soft:Brushes.Transparent};
            foreach(var w in new[]{102,96,70,86,100})
                row.ColumnDefinitions.Add(new(){Width=new GridLength(w,GridUnitType.Star)});
            for(int j=0;j<5;j++)
            {
                var cell=cells[i,j]=new TextBlock{VerticalAlignment=VerticalAlignment.Center,TextAlignment=j==0?TextAlignment.Left:TextAlignment.Right,
                    Margin=new Thickness(4,0,5,0),FontSize=i==0?11.5:12,Foreground=i==0?muted:j==0?blue:paper};
                AutomationProperties.SetAutomationId(cell,$"ResetCell{i}_{j}");
                Grid.SetColumn(cell,j);row.Children.Add(cell);
            }
            Scenarios.Children.Add(row);
        }
        string[] headers={"用券情景","用券时间","补回","折算收益","下次周重置"};
        for(int j=0;j<5;j++)cells[0,j].Text=headers[j];
        cells[0,3].ToolTip="相对于每 7 天用一整周额度的折算差值，不是额外发放的额度。";
        ready=true;
        Update(null,DateTimeOffset.Now.ToUnixTimeMilliseconds());
    }

    internal void Locate(Window owner)
    {
        var area=SystemParameters.WorkArea;
        Body.MaxHeight=Math.Max(260,area.Height-20);
        double left=owner.Left-Width-10;
        if(left<area.Left && owner.Left+owner.ActualWidth+Width+10<area.Right)left=owner.Left+owner.ActualWidth+10;
        Left=Math.Max(area.Left+4,Math.Min(area.Right-Width-4,left));
        Top=Math.Max(area.Top+4,Math.Min(area.Bottom-Math.Min(590,Body.MaxHeight)-6,owner.Top));
    }
    static string Moment(long ms)=>Watch.Local(ms).ToString("MM/dd HH:mm");
    static string Precise(long ms)=>Watch.Local(ms).ToString("MM/dd HH:mm:ss");
    void ShowCase(int row,string name,long? when,double used,string? reason=null)
    {
        cells[row,0].Text=name;
        for(int i=1;i<5;i++){cells[row,i].ToolTip=null;cells[row,i].Text="—";cells[row,i].Foreground=muted;}
        if(when is not long at||cycle==0)
        {
            cells[row,1].Text=reason??"待采样";return;
        }
        if(at>=cycle){cells[row,1].Text="先周重置";return;}
        if(row is 2 or 3 && watch.Count==1 && watch.Expires is long deadline && at>=deadline)
        {cells[row,1].Text="券先到期";return;}
        var result=ResetMath.Estimate(at,cycle,used);
        cells[row,1].Text=Moment(at);
        cells[row,2].Text=$"{result.Refill:0.#}%";
        cells[row,3].Text=result.Gain.ToString("+0.0;-0.0;0.0",CultureInfo.InvariantCulture)+"%";
        cells[row,4].Text=Moment(result.Next);
        for(int i=1;i<5;i++)
        {
            cells[row,i].Foreground=i==3?(result.Gain>=0?mint:amber):paper;
            cells[row,i].ToolTip=$"假设 {Precise(at)} 用券，实际补回 {used:0.#} 个百分点。\n折算差值 {result.Gain:+0.00;-0.00;0.00} 个百分点，下次重置估计为 {Precise(result.Next)}。";
        }
    }
    void Forecast(int row,string label,double? minutes)
    {
        if(!minutes.HasValue || !double.IsFinite(minutes.Value))
            ShowCase(row,label,null,0,"待采样");
        else ShowCase(row,label,instant+(long)Math.Min(minutes.Value*60000,Week+1),100);
    }
    void Adjust(object? sender,RoutedPropertyChangedEventArgs<double> e){if(ready)Simulate();}
    void Simulate()
    {
        ElapsedLabel.Text=$"本周期已过  {Elapsed.Value:0.#} 天";
        UsedLabel.Text=$"假设已用  {Consumed.Value:0}%";
        ShowCase(4,"自定义试算",cycle>0?cycle-Week+(long)Math.Round(Elapsed.Value*Day):null,Consumed.Value);
        if(cycle==0)
        {
            var test=ResetMath.Estimate((long)Math.Round(Elapsed.Value*Day),Week,Consumed.Value);
            cells[4,1].Text=$"第 {Elapsed.Value:0.#} 天";
            cells[4,2].Text=$"{test.Refill:0}%";cells[4,3].Text=$"{test.Gain:+0.0;-0.0;0.0}%";
            cells[4,3].Foreground=test.Gain>=0?mint:amber;
        }
    }
    internal void Update(Report? report,long now)
    {
        instant=now;
        cycle=watch.Reset>now&&watch.Reset<=now+Week+120000 && watch.Used>=0?watch.Reset:0;
        Available.Text=cycle!=0||watch is {Reset:0,Used:0}?$"{100-watch.Used:0.#}%":"—";
        Renewal.Text=cycle>0?"计划重置  "+Precise(cycle):"等待官方周期数据";
        bool expired=watch.Expires is long deadline && deadline<=now;
        TicketCount.Text=watch.Count.HasValue&&!expired?$"{watch.Count} 张":"待核对";
        Expiry.Text=expired?"到期状态待刷新":watch.Count==0?"暂无可用券":watch.Expires is long exp?"最早到期  "+Precise(exp):"未提供到期时间";
        Progress.Text=cycle>0?"本周期已过  "+ResetMath.Duration(Math.Max(0,now-cycle+Week)):"等待账号数据";
        ShowCase(1,"现在试算",now,watch.Used);
        Forecast(2,"10 分钟均速",report?.Minutes10);
        Forecast(3,"1 小时均速",report?.Minutes60);
        Simulate();
        Advice.Text=GetAdvice(now,report);
        var cd=watch.Countdown(now);
        Status.Text=error??(watch.IsScheduled()?$"{Moment(watch.Target)}  ·  {cd.Label}  {cd.Value}":
             watch.Restored>0?$"上次检测到额度恢复  {Precise(watch.Restored)}":"尚未设置预计重置时间");
        TimeNote.Text="保存后在主窗倒计时。到点未恢复会继续监测，实际恢复时提醒。";
    }
    string GetAdvice(long now,Report? report)
    {
        if(watch.Count==0)return "当前没有可用券。可用滑块比较不同用券时机。";
        if(!watch.Count.HasValue||cycle==0||watch.Expires<=now||now-watch.LastServer>600000)
            return "等待账号数据更新。表中数值只用于比较，能否兑换以官方页面为准。";
        if(watch.Used>=100)return "周额度已用尽。需要继续工作时，可到官方用量页核对并手动用券。";
        if(watch.IsScheduled()&&watch.Target>now&&watch.Target<cycle &&
            (watch.Expires==null||watch.Target<watch.Expires))
            return "已设置 Tibo 预计时间。若任务可以暂停，可等实际恢复后再决定是否用券。";
        if(watch.Expires is long t && t<cycle && watch.Count==1 &&
            report?.Minutes60 is double eta && now+eta*60000>=t)
            return "按近一小时速度，券可能先到期。结合后续任务量决定是否提前用券。";
        if(watch.Used==0)return "当前额度已满，用券不会额外增加额度。";
        if(watch.Used<=20 && watch.Expires-now>2*Day)
            return "周额度尚余至少 80%。若仅有周限额，通常需低于 80% 才能兑换。";
        if(now-cycle+Week>watch.Used*Week/100)
            return "当前折算收益为负。若近期没有急需继续的任务，可等待正常周重置。";
        return "同样用量下，越早补满折算收益越高。快用尽且有任务要继续时更合适。";
    }
    void InvalidDate(object sender,DatePickerDateValidationErrorEventArgs e)
    {
        e.ThrowException=false;error="请选择有效的本机日期。";
    }
    void Apply(long target,long now)
    {
        var before=(watch.Target,watch.ArmedAt);
        watch.Schedule(target,now);
        if(!watch.Save(Program.Folder))
        {
            (watch.Target,watch.ArmedAt)=before;error="保存失败，请检查本机数据目录权限。";Status.Text=error;return;
        }
        error=null; onChange();Update(null,now);
    }
    void Save(object sender,RoutedEventArgs e)
    {
        long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if(Date.SelectedDate is not DateTime day || !int.TryParse(Hours.Text,out var hour) || !int.TryParse(Mins.Text,out var minute))
            error="请选择日期并输入 24 小时制的小时和分钟。";
        else if(!ResetMath.TryLocal(day,hour,minute,out var ms,out var invalid))error=invalid;
        else if(ms<=now)error="请设置一个晚于当前本机时间的日期和时刻。";
        else {Apply(ms,now);return;}
        Status.Text=error;
    }
    void Clear(object sender,RoutedEventArgs e)=>Apply(0,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    void Drag(object sender,MouseButtonEventArgs e){if(e.ButtonState==MouseButtonState.Pressed)DragMove();}
    void Dismiss(object sender,RoutedEventArgs e)=>Close();
    void Keys(object sender,KeyEventArgs e){if(e.Key==Key.Escape)Close();}
}
