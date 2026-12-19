using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using static TokenLens.I18n;

namespace TokenLens;

public partial class ResetWindow : Window
{
    const long Day=86400000L, Week=7*Day;
    readonly Watch watch;
    readonly Action onChange;
    readonly TextBlock[,] cells=new TextBlock[5,5];
    readonly Brush mint,muted,paper;
    readonly DispatcherTimer savedTimer=new(){Interval=TimeSpan.FromSeconds(1.6)};
    long instant,cycle;
    bool ready,dateRejected;
    string? error;
    internal ResetWindow(Watch watch,Action onChange)
    {
        this.watch=watch;this.onChange=onChange;
        InitializeComponent();
        mint=(Brush)Resources["Accent"];
        muted=(Brush)Resources["Quiet"];
        paper=(Brush)Resources["Ink"];
        savedTimer.Tick+=(_,_)=>ResetFeedback();
        Closed+=(_,_)=>savedTimer.Stop();
        Date.Language=System.Windows.Markup.XmlLanguage.GetLanguage(T("zh-CN","en-US"));
        // Unlike DisplayDateStart, blacking out past days keeps the calendar grid complete.
        Date.BlackoutDates.AddDatesInPast();
        var initial=watch.IsScheduled() && watch.Target>DateTimeOffset.Now.ToUnixTimeMilliseconds()
            ? Watch.Local(watch.Target).DateTime:DateTime.Now.AddHours(1);
        Date.SelectedDate=initial.Date;
        Hours.Text=initial.Hour.ToString("D2");Mins.Text=initial.Minute.ToString("D2");
        TimeZoneLabel.Text=T($"本机时间  UTC{DateTimeOffset.Now:zzz}  ·  24 小时制",
                             $"Local time  UTC{DateTimeOffset.Now:zzz}  ·  24-hour");
        for(int i=0;i<5;i++)
        {
            var row=new Grid{Height=i==0?28:30};
            foreach(var w in new[]{93,100,65,85,105})
                row.ColumnDefinitions.Add(new(){Width=new GridLength(w,GridUnitType.Star)});
            if(i==4)
            {
                var highlight=new Border{Background=(Brush)Resources["Surface"],CornerRadius=new CornerRadius(6),Margin=new Thickness(-8,0,-8,0)};
                Grid.SetColumnSpan(highlight,5);row.Children.Add(highlight);
            }
            for(int j=0;j<5;j++)
            {
                var cell=cells[i,j]=new TextBlock{VerticalAlignment=VerticalAlignment.Center,TextAlignment=j==0?TextAlignment.Left:TextAlignment.Right,
                    FontSize=i==0?12:13,Foreground=i==0?muted:paper};
                if(i!=0 && j==3)cell.FontWeight=FontWeights.SemiBold;
                AutomationProperties.SetAutomationId(cell,$"ResetCell{i}_{j}");
                Grid.SetColumn(cell,j);row.Children.Add(cell);
            }
            Scenarios.Children.Add(row);
        }
        string[] headers={T("情景","Scenario"),T("用券时间","Use credit at"),T("补回","Refill"),
                          T("折算收益","Adjusted gain"),T("下次周重置","Next reset")};
        for(int j=0;j<5;j++)cells[0,j].Text=headers[j];
        cells[0,3].ToolTip=T("相对于每 7 天用一整周额度的折算差值，不是额外发放的额度。",
            "Compares usage with an even pace over seven days. It does not grant extra quota.");
        Date.SelectedDateChanged+=(_,_)=>{dateRejected=false;ResetFeedback();};
        Hours.TextChanged+=(_,_)=>ResetFeedback();
        Mins.TextChanged+=(_,_)=>ResetFeedback();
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
        Shell.Measure(new Size(Width,double.PositiveInfinity));
        Top=Math.Max(area.Top+4,Math.Min(area.Bottom-Shell.DesiredSize.Height-8,owner.Top));
    }
    static string Moment(long ms)=>Watch.Local(ms).ToString("MM/dd HH:mm",CultureInfo.InvariantCulture);
    static string Precise(long ms)=>Watch.Local(ms).ToString("MM/dd HH:mm:ss",CultureInfo.InvariantCulture);
    void ShowCase(int row,string name,long? when,double used)
    {
        cells[row,0].Text=name;
        for(int i=1;i<5;i++){cells[row,i].ToolTip=null;cells[row,i].Text="—";cells[row,i].Foreground=muted;}
        if(when is not long at||cycle==0)
        {
            cells[row,1].Text=T("待采样","Collecting data");return;
        }
        if(at>=cycle){cells[row,1].Text=T("先周重置","Resets first");return;}
        if(row is 2 or 3 && watch.Count==1 && watch.Expires is long deadline && at>=deadline)
        {cells[row,1].Text=T("券先到期","Expires first");return;}
        var result=ResetMath.Estimate(at,cycle,used);
        cells[row,1].Text=Moment(at);
        cells[row,2].Text=$"{result.Refill:0.#}%";
        cells[row,3].Text=result.Gain.ToString("+0.0;-0.0;0.0",CultureInfo.InvariantCulture)+"%";
        cells[row,4].Text=Moment(result.Next);
        var tooltip=T($"假设 {Precise(at)} 用券，实际补回 {used:0.#} 个百分点。\n折算差值 {result.Gain:+0.00;-0.00;0.00} 个百分点，下次重置估计为 {Precise(result.Next)}。",
            $"Using a reset credit on {Precise(at)} would restore {used:0.#} percentage points.\nAdjusted gain {result.Gain:+0.00;-0.00;0.00} percentage points. Next reset around {Precise(result.Next)}.");
        for(int i=1;i<5;i++)
        {
            cells[row,i].Foreground=i==3 && result.Gain>0?mint:paper;
            cells[row,i].ToolTip=tooltip;
        }
    }
    void Forecast(int row,string label,double? minutes)
    {
        if(!minutes.HasValue || !double.IsFinite(minutes.Value))
            ShowCase(row,label,null,0);
        else ShowCase(row,label,instant+(long)Math.Min(minutes.Value*60000,Week+1),100);
    }
    void Adjust(object? sender,RoutedPropertyChangedEventArgs<double> e){if(ready)Simulate();}
    void Simulate()
    {
        ElapsedLabel.Text=$"{Elapsed.Value:0.#} "+T("天",Elapsed.Value==1?"day":"days");
        UsedLabel.Text=$"{Consumed.Value:0}%";
        ShowCase(4,T("自定义试算","Custom"),cycle>0?cycle-Week+(long)Math.Round(Elapsed.Value*Day):null,Consumed.Value);
        if(cycle==0)
        {
            var test=ResetMath.Estimate((long)Math.Round(Elapsed.Value*Day),Week,Consumed.Value);
            cells[4,1].Text=T($"第 {Elapsed.Value:0.#} 天",$"Day {Elapsed.Value:0.#}");
            cells[4,2].Text=$"{test.Refill:0}%";cells[4,3].Text=$"{test.Gain:+0.0;-0.0;0.0}%";
            cells[4,3].Foreground=test.Gain>0?mint:paper;
        }
    }
    internal void Update(Report? report,long now)
    {
        instant=now;
        cycle=watch.Reset>now&&watch.Reset<=now+Week+120000 && watch.Used>=0?watch.Reset:0;
        Available.Text=cycle!=0||watch is {Reset:0,Used:0}?$"{100-watch.Used:0.#}%":"—";
        Renewal.Text=cycle>0?T("计划重置  ","Next reset  ")+Precise(cycle):T("等待官方周期数据","Waiting for reset data");
        bool expired=watch.Expires is long deadline && deadline<=now;
        TicketCount.Text=watch.Count.HasValue&&!expired?$"{watch.Count}"+T(" 张",""):T("待核对","Checking");
        Expiry.Text=expired?T("到期状态待刷新","Checking expiration"):
            watch.Count==0?T("暂无可用券","No credits available"):
            watch.Expires is long exp?T("最早到期  ",watch.Count==1?"Expires  ":"Earliest expiration  ")+Precise(exp):
            T("未提供到期时间","No expiration date provided");
        Progress.Text=cycle>0?T("本周期已过  ","Elapsed  ")+ResetMath.Duration(Math.Max(0,now-cycle+Week)):
            T("等待账号数据","Waiting for account data");
        ShowCase(1,T("现在试算","Now"),now,watch.Used);
        Forecast(2,T("10 分钟均速","10 min avg."),report?.Minutes10);
        Forecast(3,T("1 小时均速","1 hr avg."),report?.Minutes60);
        Simulate();
        Advice.Text=GetAdvice(now,report);
        UpdateStatus(now);
    }
    void UpdateStatus(long now)
    {
        var cd=watch.Countdown(now);
        Status.Foreground=error==null?paper:Brushes.LightSalmon;
        Status.Text=error??(watch.IsScheduled()?$"{Moment(watch.Target)}  ·  {cd.Label}  {cd.Value}":
             watch.Restored>0?T("上次检测到额度恢复  ","Last reset detected  ")+Precise(watch.Restored):
             T("尚未设置预计重置时间","No estimated reset time set"));
    }
    string GetAdvice(long now,Report? report)
    {
        if(watch.Count==0)return T("当前没有可用券。可用滑块比较不同用券时机。",
            "No reset credits available. Use the sliders to compare scenarios.");
        if(!watch.Count.HasValue||cycle==0||watch.Expires<=now||now-watch.LastServer>600000)
            return T("等待账号数据更新。表中数值只用于比较，能否兑换以官方页面为准。",
                "Waiting for account data. Check the official usage page for eligibility.");
        if(watch.Used>=100)return T("周额度已用尽。需要继续工作时，可到官方用量页核对并手动用券。",
            "Weekly quota exhausted. To continue, redeem a credit on the usage page.");
        if(watch.IsScheduled()&&watch.Target>now&&watch.Target<cycle &&
            (watch.Expires==null||watch.Target<watch.Expires))
            return T("若任务可以暂停，可等 Tibo 预计的重置发生后再决定是否用券。",
                "If work can wait, check for the expected reset before using a credit.");
        if(watch.Expires is long t && t<cycle && watch.Count==1 &&
            report?.Minutes60 is double eta && now+eta*60000>=t)
            return T("按近一小时速度，券可能先到期。结合后续任务量决定是否提前用券。",
                "At the past hour’s rate, the credit may expire before quota runs out.");
        if(watch.Used==0)return T("当前额度已满，用券不会额外增加额度。",
            "Your quota is full. A reset would add nothing.");
        if(watch.Used<=20 && watch.Expires-now>2*Day)
            return T("周额度尚余至少 80%。若仅有周限额，通常需低于 80% 才能兑换。",
                "For weekly-only limits, you usually need less than 80% left to redeem.");
        if(now-cycle+Week>watch.Used*Week/100)
            return T("当前折算收益为负。若近期没有急需继续的任务，可等待正常周重置。",
                "Adjusted gain is negative. If work can wait, let the weekly quota reset.");
        return T("同样用量下，越早补满折算收益越高。快用尽且有任务要继续时更合适。",
            "At equal usage, earlier resets yield more. Consider a credit near depletion.");
    }
    void Scale(UIElement element,double x,double y)
    {
        if(element.RenderTransform is not ScaleTransform scale || scale.IsFrozen)
            element.RenderTransform=scale=new ScaleTransform();
        void Ease(DependencyProperty property,double value)
        {
            double from=(double)scale.GetValue(property);
            scale.SetValue(property,value);
            var animation=IsVisible && SystemParameters.ClientAreaAnimation
                ? new DoubleAnimation(from,value,TimeSpan.FromMilliseconds(140))
                  {EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop}
                : null;
            scale.BeginAnimation(property,animation);
        }
        Ease(ScaleTransform.ScaleXProperty,x);Ease(ScaleTransform.ScaleYProperty,y);
    }
    void BeginDrag(object sender,DragStartedEventArgs e)=>GripFeedback((Thumb)sender,true);
    void EndDrag(object sender,DragCompletedEventArgs e)=>GripFeedback((Thumb)sender,false);
    void GripFeedback(Thumb thumb,bool dragging)
    {
        var label=thumb.TemplatedParent==Elapsed?ElapsedLabel:UsedLabel;
        label.Foreground=dragging?mint:paper;
        if(thumb.Template.FindName("Dot",thumb) is UIElement dot)
            Scale(dot,dragging?1.4:1,dragging?1.16:1);
    }
    void ResetFeedback()
    {
        savedTimer.Stop();
        Checkmark.Visibility=Visibility.Collapsed;
        SaveLabel.Text=T("保存时间","Save time");
    }
    void Saved()
    {
        if(!IsVisible)return;
        Checkmark.Visibility=Visibility.Visible;
        Checkmark.RenderTransform=new ScaleTransform(.5,.5);
        Scale(Checkmark,1,1);
        SaveLabel.Text=T("已保存","Saved");
        savedTimer.Start();
    }
    void InvalidDate(object sender,DatePickerDateValidationErrorEventArgs e)
    {
        e.ThrowException=false;ResetFeedback();dateRejected=true;
        error=T("请选择有效的本机日期。","Choose a valid local date.");
        UpdateStatus(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }
    void Apply(long target,long now)
    {
        var before=(watch.Target,watch.ArmedAt,watch.DueNotified);
        watch.Schedule(target,now);
        if(!watch.Save(Program.Folder))
        {
            (watch.Target,watch.ArmedAt,watch.DueNotified)=before;
            error=T("保存失败，请检查本机数据目录权限。","Could not save. Check write access to the local data folder.");
            UpdateStatus(now);return;
        }
        error=null; onChange();UpdateStatus(now);
        if(target>0)Saved();
    }
    void Save(object sender,RoutedEventArgs e)
    {
        ResetFeedback();
        long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        // A DatePicker reverts invalid text on focus loss, just before the Save click.
        if(dateRejected)
        {
            dateRejected=false;
            error=T("日期无效。请核对当前显示的日期后再保存。","Invalid date. Check the displayed date before saving again.");
        }
        else if(Date.SelectedDate is not DateTime day || !int.TryParse(Hours.Text,out var hour) || !int.TryParse(Mins.Text,out var minute))
            error=T("请选择日期并输入 24 小时制的小时和分钟。","Choose a date and enter the time in 24-hour format.");
        else if(!ResetMath.TryLocal(day,hour,minute,out var ms,out var invalid))error=invalid;
        else if(ms<=now)error=T("请设置一个晚于当前本机时间的日期和时刻。","Choose a future date and time in your local time zone.");
        else {Apply(ms,now);return;}
        UpdateStatus(now);
    }
    void Clear(object sender,RoutedEventArgs e)
    {
        ResetFeedback();dateRejected=false;Apply(0,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }
    void Drag(object sender,MouseButtonEventArgs e){if(e.ButtonState==MouseButtonState.Pressed)DragMove();}
    void Dismiss(object sender,RoutedEventArgs e)=>Close();
    void Keys(object sender,KeyEventArgs e){if(e.Key==Key.Escape)Close();}
}
