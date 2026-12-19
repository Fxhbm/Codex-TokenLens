using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Globalization;
using static TokenLens.I18n;

namespace TokenLens;
public partial class Dashboard : Window
{
    static readonly Brush Amber=new SolidColorBrush(Color.FromRgb(255,194,116));
    static readonly Brush Coral=new SolidColorBrush(Color.FromRgb(255,130,126));

    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(3)};
    readonly DispatcherTimer clock=new(){Interval=TimeSpan.FromMilliseconds(500)};
    readonly QuotaReader reader=new();
    readonly Watch watch;
    readonly bool running;
    long nextPoll,lastTick=-1,lastSaved;
    int failures;
    bool polling;
    QuotaNotice? noticeWindow;
    Report? previous;
    bool compact, busy, stopped;
    Meter? meter;
    internal Dashboard(bool run)
    {
        InitializeComponent();
        running=run;
        Loaded+=(_,_)=>UpdatePin(false);
        UpdatePin(false);
        watch=Watch.Load(Program.Folder);
        ClockTick();
        Graph.Inspection+=label=>
        {
            Axis.Visibility=label==null?Visibility.Visible:Visibility.Hidden;
            Reading.Text=label??"";
        };
        ConfigureLink(OpenQuota,QuotaChevron);
        ConfigureLink(OpenProjects,ProjectChevron);
        var area=SystemParameters.WorkArea;
        MaxHeight=Math.Max(200,area.Height-16);
        Left=area.Right-Width-20;
        Top=area.Top+50;
        if(!run)return;
        timer.Tick+=async (_,_)=>await Refresh();
        clock.Tick+=(_,_)=>ClockTick();
        Loaded+=async (_,_)=>{ ClampVertical();timer.Start();clock.Start();_ = Poll();await Refresh(); };
        Closed+=(_,_)=>{ stopped=true;timer.Stop();clock.Stop();reader.Dispose();watch.Save(Program.Folder); };
    }
    void ClockTick()
    {
        long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if(lastTick==now/1000)return;
        lastTick=now/1000;
        ServerStatus.Text=failures>0?T("接口重试中 · 读本机日志","Retrying connection · Using local logs"):
            watch.LastServer>0?T($"账号核对  {Local(watch.LastServer):HH:mm:ss}",$"Quota checked at {Local(watch.LastServer):HH:mm:ss}"):
            T("正在核对额度","Checking quota…");
        ServerStatus.Foreground=failures>0?Amber:(Brush)Resources["Quiet"];
        ServerStatus.ToolTip=T("本机每 3 秒扫描，空闲时也会向官方客户端只读查询账号周额度。",
            "Scans local logs every 3 seconds. Checks weekly quota through the Codex client even when idle.");
        Coupon.Text=watch.Count==0?T("无可用重置券","No reset credits"):
            watch.Count>0?T($"重置券   {watch.Count} 张",$"Reset credits   {watch.Count}"):T("重置券 · 待核对","Checking reset credits…");
        CouponExpiry.Text=watch.Count>0 && watch.Expires>now?
            T($"{Local(watch.Expires.Value):MM/dd  HH:mm} 到期",$"Expires {Local(watch.Expires.Value):MMM d  HH:mm}"):"";
        Coupon.ToolTip=CouponExpiry.ToolTip=watch.Expires>now?
            T($"本机时间 {Local(watch.Expires.Value):yyyy/MM/dd HH:mm:ss} 截止兑换。点击试算收益。",
              $"Redeem by {Local(watch.Expires.Value):MMM d, yyyy HH:mm:ss} local time. Click to compare reset times."):
            T("仅查阅，不自动使用。","TokenLens never redeems credits automatically.");
        UpdateCountdown(now);
        // Never replace a real quota alert with a time estimate. A late
        // account update may replace the estimate with a confirmed result.
        if(noticeWindow is {Kind:Alarm.Due} due &&
           (!watch.IsScheduled() || due.ScheduledFor!=watch.Target))due.Close();
        if(running && IsLoaded && !stopped && noticeWindow==null &&
           watch.CheckDeadline(now)==Alarm.Due)Handle(Alarm.Due,true);
        quotaWindow?.Update(previous,now);
        if(running&&IsLoaded&&!stopped && !polling&&now>=nextPoll)_=Poll();
    }
    void UpdateCountdown(long now)
    {
        bool scheduled=watch.IsScheduled();
        bool resized=(CountdownBand.Visibility==Visibility.Visible)!=scheduled;
        if(scheduled)
        {
            bool overdue=now>=watch.Target;
            var target=Local(watch.Target);
            var time=watch.Countdown(now).Value;
            CountdownLabel.Text=overdue?T("Tibo 重置已超时","Tibo reset overdue"):T("Tibo 重置倒计时","Tibo reset in");
            CountdownTarget.Text=T((overdue?"原定 ":"预计 ")+target.ToString("MM/dd  HH:mm"),
                (overdue?"Due ":"Est. ")+target.ToString("MMM d  HH:mm",CultureInfo.InvariantCulture));
            CountdownTime.Text=time;
            CountdownTime.Foreground=overdue?Amber:(Brush)Resources["Mint"];
            CountdownBand.Background=overdue?LateSurface:Highlight;
            CountdownTarget.ToolTip=T($"本机时间  {target:yyyy/MM/dd HH:mm zzz}",$"Local time  {target:MMM d, yyyy HH:mm zzz}");
            System.Windows.Automation.AutomationProperties.SetName(CountdownBand,
                $"{CountdownLabel.Text} {CountdownTarget.Text} {time}"+T("，点击修改",". Click to edit."));
        }
        if(!resized)return;
        CountdownBand.Visibility=scheduled?Visibility.Visible:Visibility.Collapsed;
        if(IsLoaded)ClampVertical();
    }
    async Task Poll()
    {
        if(!running||polling||stopped)return;
        polling=true;
        try
        {
            var live=await reader.ReadAsync();
            if(stopped)return;
            if(live==null){failures++;return;}
            failures=0;
            if(live.Count!=null)watch.Count=live.Count;
            if(live.Expires!=null||live.Count==0||watch.Expires<=live.At)watch.Expires=live.Expires;
            Handle(watch.Observe(live.At,live.Used,live.Reset,true),true);
            if(previous!=null)ShowReport(previous);
        }
        finally
        {
            polling=false;
            var now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            int delay=failures==0?watch.PollSeconds(now):Math.Min(90,failures*15);
            nextPoll=now+delay*1000;lastTick=-1;
        }
    }
    void Handle(Alarm alarm,bool save)
    {
        if(!running)return;
        if(save||alarm!=Alarm.None||watch.At-lastSaved>=60000)
        { watch.Save(Program.Folder);lastSaved=watch.At; }
        if(alarm==Alarm.None)return;
        lastTick=-1;
        nextPoll=0;
        noticeWindow?.Close();
        noticeWindow=new QuotaNotice(alarm,watch);
        noticeWindow.Closed+=(_,_)=>noticeWindow=null;
        noticeWindow.Show();
    }
    async Task Refresh()
    {
        if(busy||stopped)return;
        busy=true;
        try
        {
            var result=await Task.Run(()=>
            {
                bool first=meter==null;
                meter??=new Meter(Program.CodexHome,Program.Folder);
                return meter.Read(first ? v=>Dispatcher.InvokeAsync(()=>{ if(!stopped) ShowReport(v); }) : null);
            });
            if(!stopped)ShowReport(result);
        }
        catch(Exception)
        {
            Warning.Text=T("暂时无法读取日志，正在重试","Could not read local logs. Retrying…"); Warning.Visibility=Visibility.Visible;
            Stamp.Text=T("读取异常","Read error"); Indicator.Fill=Amber;
        }
        finally{busy=false;}
    }
    internal static string N(long n)=>n.ToString("N0",CultureInfo.InvariantCulture);
    internal static string TokenUnit(long n)=>T("Token",n==1?"token":"tokens");
    internal static string Short(long n)
    {
        if(!English)return n>=100000000 ? $"{n/1e8:0.##} 亿" : n>=10000 ? $"{n/1e4:0.#} 万" : N(n);
        // Promote values that would round to 1000K or 1000M.
        if(n>=999_995_000)return (n/1e9).ToString("0.##",CultureInfo.InvariantCulture)+"B";
        if(n>=999_995)return (n/1e6).ToString("0.##",CultureInfo.InvariantCulture)+"M";
        return n>=1000?(n/1e3).ToString("0.##",CultureInfo.InvariantCulture)+"K":N(n);
    }
    static void ConfigureLink(Button button, FrameworkElement arrow)
    {
        var shift=new TranslateTransform();
        arrow.RenderTransform=shift;
        button.MouseEnter+=(_,_)=>Motion.To(shift,TranslateTransform.XProperty,shift.X,3,135);
        button.MouseLeave+=(_,_)=>Motion.To(shift,TranslateTransform.XProperty,shift.X,0,135);
    }

    void ShowPanel(Window panel)
    {
        // Show can synchronously render the first frame. Hide the root before
        // creating the HWND and only start the transition once layout is ready.
        if(Motion.Enabled && panel.Content is FrameworkElement body)
        {
            body.Opacity=0;
            double offset=panel.Left<Left?10:-10;
            panel.Loaded+=(_,_)=>Motion.Reveal(body,offset,0);
        }
        panel.Show();
    }

    void ShowLinks()
    {
        bool quota=quotaWindow!=null;
        bool projects=projectWindow!=null;
        QuotaLink.Text=quota?T("收起试算","Close"):T("用券试算","Plan reset");
        System.Windows.Automation.AutomationProperties.SetName(OpenQuota,quota?
            T("收起试算","Close reset planner"):T("周额度与重置券","Weekly quota and reset credits"));
        System.Windows.Automation.AutomationProperties.SetName(OpenProjects,projects?
            T("收起排行","Close project rankings"):T("展开项目用量排行","Open project rankings"));
        QuotaLink.Foreground=(Brush)Resources[quota?"Mint":"Quiet"];
        ShowAll.Foreground=(Brush)Resources[projects?"Mint":"Quiet"];
        OpenQuota.Background=quota?Highlight:Surface;
        OpenProjects.Background=projects?Highlight:Brushes.Transparent;
    }
    static readonly Brush Surface=new SolidColorBrush(Color.FromRgb(32,32,35));
    static readonly Brush Highlight=new SolidColorBrush(Color.FromRgb(28,51,48));
    static readonly Brush LateSurface=new SolidColorBrush(Color.FromRgb(53,42,31));

    ProjectWindow? projectWindow;
    ResetWindow? quotaWindow;
    internal void ToggleQuota(object sender,RoutedEventArgs e)
    {
        if(quotaWindow!=null){quotaWindow.Close();return;}
        projectWindow?.Close();
        quotaWindow=new ResetWindow(watch,()=>{lastTick=-1;ClockTick();}){Owner=this,Topmost=Topmost};
        quotaWindow.Closed+=(_,_)=>{quotaWindow=null;ShowLinks();};
        quotaWindow.Update(previous,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        quotaWindow.Locate(this);
        ShowPanel(quotaWindow);
        ShowLinks();
    }
    internal void ToggleProjects(object sender,RoutedEventArgs e)
    {
        if(projectWindow!=null){ projectWindow.Close();return; }
        quotaWindow?.Close();
        projectWindow=new ProjectWindow{Owner=this,Topmost=Topmost};
        projectWindow.Closed+=(_,_)=>{projectWindow=null;ShowLinks();UpdateLeader(previous);};
        UpdateLeader(previous);
        projectWindow.Locate(this);
        ShowPanel(projectWindow);
        ShowLinks();
    }
    void UpdateLeader(Report? r)
    {
        if(r==null)return;
        int count=r.Projects.Count(p=>p.Today>0);
        var first=r.Projects.FirstOrDefault(p=>p.Today>0);
        ShowAll.Text=projectWindow==null?T($"全部项目  {count}",$"Projects  {N(count)}"):T("收起排行","Close projects");
        Leader.Text=first?.Name??T("今天暂无消耗","No usage today");
        LeaderUsage.Text=first==null?"":Short(first.Today);
        LeaderShare.Text=first==null||r.Today==0?"":$"{100d*first.Today/r.Today:0.#}%";
        OpenProjects.ToolTip=first==null?T("展开项目排行","Show project rankings"):
            T($"{first.Name}   {N(first.Today)} Token\n占本机今日用量的 {100d*first.Today/r.Today:0.00}%，含重置前用量。点击查看全部。",
              $"{first.Name}   {N(first.Today)} {TokenUnit(first.Today)}\n{100d*first.Today/r.Today:0.00}% of today’s local usage, including activity before the reset. Click to see all projects.");
        if(previous!=null)projectWindow?.Display(previous);
    }
    static DateTimeOffset Local(long ms)=>DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime();
    static string Duration(double m)
    {
        if(m<=0)return T("已用尽","Depleted");
        if(m<1)return T("不足 1 分","< 1 min");
        if(m>=1440*30)return T("超 30 天","> 30 days");
        int min=(int)Math.Round(m);
        if(min>=1440)return T($"{min/1440} 天 {min%1440/60} 时",$"{min/1440}d {min%1440/60}h");
        if(min>=60)return T($"{min/60} 时 {min%60:D2} 分",$"{min/60}h {min%60:D2}m");
        return T($"{min} 分钟",$"{min} min");
    }
    static void Prediction(Report r,double? minutes,TextBlock span,TextBlock end)
    {
        string a="—",b=T("待采样","Sampling…");
        bool resetsFirst=false;
        if(r.Left==0){a=T("已用尽","Depleted");b=T("等待重置","Awaiting reset");}
        else if(minutes is double m)
        {
            if(m*60000 >= r.Reset-r.Now.ToUnixTimeMilliseconds())
            {
                a=Duration((r.Reset-r.Now.ToUnixTimeMilliseconds())/60000d);
                resetsFirst=true;
                b=T("先重置","Resets first");
            }
            else
            {
                var t=r.Now.AddMinutes(Math.Round(m));
                string day=(t.Date-r.Now.Date).Days switch
                {
                    0=>T("今天","Today"),
                    1=>T("明天","Tomorrow"),
                    _=>t.ToString(T("MM/dd","MMM d"),CultureInfo.InvariantCulture)
                };
                a=Duration(m);b=day+" "+t.ToString("HH:mm");
            }
        }
        else if(r.Remaining is not null){a=T("暂无消耗","No usage");b="—";}
        span.Text=a;end.Text=b;
        span.ToolTip=end.ToolTip=resetsFirst?
            T("按此速度，本周期内不会用完。这里显示距离重置的时间。","At this rate, your quota resets before it runs out. Time left shows the time until reset."):
            T("按对应时段的平均每分钟 Token 数外推","Based on average tokens per minute over this period.");
    }
    internal void ShowReport(Report r)
    {
        if(!ReferenceEquals(r,previous) && r.Pending==0)
        {
            previous=r;
            if(r.RawUsed.HasValue && r.Reset>r.Now.ToUnixTimeMilliseconds())
                Handle(watch.Observe(r.LastQuota,r.RawUsed.Value,r.Reset,false),false);
        }
        if(watch.At>0)r.Sync(watch.At,watch.Used,watch.Reset,watch.Restored);
        if(r.Pending==0)UpdateLeader(r);
        long now=r.Now.ToUnixTimeMilliseconds();
        var mint=(Brush)Resources["Mint"];
        Brush main=r.Left is <=10 ? Coral:r.Left is <=25 ? Amber:mint;
        bool stale=now-r.LastQuota>=600000;
        Stamp.Text=r.Now.ToString("HH:mm:ss");
        Indicator.Fill=stale||failures>0||r.Errors>0?Amber:mint;
        string notice=r.Errors>0 && !Zstd.Available?
            T($"{r.Errors} 份日志未读。压缩历史需要默认路径的 Git for Windows。",
              $"Unread logs · {N(r.Errors)}. Compressed logs require Git for Windows in its default location."):
            r.Errors>0?T($"{r.Errors} 份日志未完整读取，统计可能偏低",
              $"Incomplete logs · {N(r.Errors)}. Usage may be understated."):
            r.Used==null?T("尚无有效周额度，等待 Codex 更新","Waiting for weekly quota data from Codex."):
            stale?T($"上次额度快照  {Local(r.LastQuota):MM/dd HH:mm}  ·  等待更新",
              $"Last quota update  {Local(r.LastQuota):MMM d HH:mm}  ·  Refreshing…"):"";
        Warning.Text=notice;Warning.Visibility=notice.Length==0?Visibility.Collapsed:Visibility.Visible;
        Stamp.ToolTip=failures>0?ServerStatus.Text:r.LastQuota==0?T("本地扫描时间","Last local scan"):
            T($"上次额度快照  {Local(r.LastQuota):MM/dd HH:mm:ss}",$"Last quota update  {Local(r.LastQuota):MMM d HH:mm:ss}");
        ResetLabel.Text=r.Used!=null && r.Reset>0?
            T($"周重置  {Local(r.Reset):MM/dd  HH:mm}",$"Resets {Local(r.Reset):MMM d  HH:mm}"):
            T("等待新周期时间","Waiting for reset time");
        Percent.Text=r.Left.HasValue?$"{r.Left:0.#}%":"—";
        Percent.Foreground=r.Left<=25?main:(Brush)Resources["Paper"];
        Percent.ToolTip=r.Used.HasValue?
            T($"账号周额度已用 {r.Used:0.#}%  ·  {ResetLabel.Text}",$"{r.Used:0.#}% of weekly quota used  ·  {ResetLabel.Text}"):
            T("无有效快照","Quota data unavailable");
        Dial.ShowLevel(r.Left??0,main);
        Estimated.Text=r.Remaining.HasValue?$"≈ {Short(r.Remaining.Value)} {TokenUnit(r.Remaining.Value)}":
            T("等待用量样本","Sampling usage…");
        Estimated.FontSize=r.Remaining.HasValue?20:15;
        Hero.ToolTip=r.Remaining.HasValue?
            T($"预计剩余 {N(r.Remaining.Value)} Token，按{r.Basis}的用量与额度变化估算。",
              $"About {N(r.Remaining.Value)} {TokenUnit(r.Remaining.Value)} left.\nBased on usage and quota changes over {r.Basis}."):
            T("积累足够额度变化后估算 Token 余额","An estimate will appear once there is enough quota history.");
        WeekLabel.Text=r.Used.HasValue?T($"本周期已用  ·  {r.Used:0.#}%",$"This week  ·  {r.Used:0.#}% used"):T("本周期已用","This week");
        Week.Text=r.Used!=null?N(r.Week):"—";
        Lifetime.Text=r.Pending>0?T($"汇总中 · 还剩 {r.Pending} 份",$"Scanning · {N(r.Pending)} left"):N(r.Lifetime);
        Today.Text=N(r.Today);Hour.Text=N(r.Hour);Ten.Text=N(r.Ten);

        Scope.Text=T($"本机全部会话  ·  含缓存  ·  {r.Active} 路活跃",$"Local  ·  Includes cache  ·  {N(r.Active)} active");
        Scope.ToolTip=T("活跃数为近 10 分钟有新增用量的会话数，包含子代理",
            "Active sessions used tokens in the last 10 minutes. This includes subagents.");
        Graph.Display(r.Bars,r.Now);
        Prediction(r,r.Minutes10,TimeTen,EndTen);Prediction(r,r.Minutes60,TimeHour,EndHour);
        Source.Text=T($"本机 {N(r.Files)} 份会话日志，按新增 Token 汇总。近 10 分钟包含在近 1 小时内。",
            $"Totals count new tokens across {N(r.Files)} local session {(r.Files==1?"log":"logs")}. The last hour includes the last 10 minutes.");
        Breakdown.Text=r.Used.HasValue&&r.Reset>0?
            T($"本周期从 {Local(r.Reset).AddDays(-7):MM/dd HH:mm} 起，含缓存 {N(r.Cached)}，扣除缓存后 {N(r.Week-r.Cached)}。",
              $"Since {Local(r.Reset).AddDays(-7):MMM d HH:mm}  ·  {N(r.Cached)} cached and {N(r.Week-r.Cached)} uncached tokens."):
            T("等待下一次账号额度快照。","Waiting for the next quota update.");
        Basis.Text=r.Remaining.HasValue && r.CalibrationPoints>0?
            T($"{r.Basis}内观测到 {Short(r.CalibrationTokens)} Token，额度下降 {r.CalibrationPoints:0.#} 个百分点，据此折算余额。",
              $"The estimate uses data from {r.Basis}. Usage totaled {Short(r.CalibrationTokens)} {TokenUnit(r.CalibrationTokens)} and quota fell by {r.CalibrationPoints:0.#} percentage {(r.CalibrationPoints==1?"point":"points")}."):
            T("额度数据不足时不预测剩余 Token。","More quota data is needed to estimate remaining tokens.");
        ContextInfo.Text=r.Capacity>0?
            T($"最近主会话 {Local(r.ContextTime):HH:mm} 的上下文约余 {N(Math.Max(0,r.Capacity-r.Context))} / {N(r.Capacity)}，与周额度分开。",
              $"Latest conversation at {Local(r.ContextTime):HH:mm}  ·  About {N(Math.Max(0,r.Capacity-r.Context))} of {N(r.Capacity)} context tokens left. Context and weekly quota are separate."):"";
        Title=r.Left.HasValue?T($"Codex · 周额度剩余 {r.Left:0.#}% · Token",$"Codex · {r.Left:0.#}% of weekly quota left · TokenLens"):
            T("Codex · Token 用量","Codex · Token usage");
    }
    void ClampVertical()
    {
        UpdateLayout();
        var work=SystemParameters.WorkArea;
        if(Left>=work.Left && Left<work.Right && Top>=work.Top && Top<work.Bottom)
            Top=Math.Max(work.Top,Math.Min(Top,work.Bottom-ActualHeight-8));
    }
    void DragTitle(object sender, MouseButtonEventArgs e)
    {
        if(e.ChangedButton!=MouseButton.Left)return;
        if(e.ClickCount==2){SwitchMode();return;}
        if(Mouse.LeftButton==MouseButtonState.Pressed)DragMove();
    }
    void TogglePin(object sender,RoutedEventArgs e)
    {
        Topmost=!Topmost;
        if(projectWindow!=null)projectWindow.Topmost=Topmost;
        if(quotaWindow!=null)quotaWindow.Topmost=Topmost;
        UpdatePin(true);
    }
    void UpdatePin(bool animate)
    {
        double angle=Topmost?0:45;
        if(animate)Motion.To(PinAngle,RotateTransform.AngleProperty,PinAngle.Angle,angle,160);
        else PinAngle.Angle=angle;
        Pin.Foreground=(Brush)Resources[Topmost?"Mint":"Quiet"];
        PinIcon.Fill=Topmost?Pin.Foreground:Brushes.Transparent;
        Pin.ToolTip=Topmost?T("已置顶 · 点击取消","Pinned · Click to unpin"):T("未置顶 · 点击置顶","Unpinned · Click to keep on top");
        System.Windows.Automation.AutomationProperties.SetName(Pin,(string)Pin.ToolTip);
    }
    void ToggleCompact(object sender,RoutedEventArgs e)=>SwitchMode();
    internal void SwitchMode()
    {
        compact=!compact;
        Shrink.ToolTip=compact?T("展开全部数据","Show all data"):T("切换精简模式","Switch to compact mode");
        System.Windows.Automation.AutomationProperties.SetName(Shrink,(string)Shrink.ToolTip);
        CompactIcon.Data=Geometry.Parse(compact?"M 2,6 L 2,2 L 6,2 M 10,14 L 14,14 L 14,10 M 2,2 L 6,6 M 10,10 L 14,14":"M 2,6 L 6,6 L 6,2 M 10,14 L 10,10 L 14,10 M 6,6 L 1.5,1.5 M 10,10 L 14.5,14.5");
        if(!compact && IsVisible)Motion.Reveal(ExpandedBody);
        ExpandedBody.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
        CompactUsage.Visibility=PaddingBottom.Visibility=compact?Visibility.Visible:Visibility.Collapsed;
        Viewport.ScrollToTop();
        ClampVertical();
    }
    internal void ToggleMore(object sender,RoutedEventArgs e)
    {
        bool show=Details.Visibility!=Visibility.Visible;
        if(show && IsVisible)Motion.Reveal(Details);
        Details.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        MoreLabel.Text=show?T("收起说明","Hide details"):T("统计说明","Details");
        System.Windows.Automation.AutomationProperties.SetName(More,MoreLabel.Text);
        Motion.To(MoreAngle,RotateTransform.AngleProperty,MoreAngle.Angle,show?180:0,175);
        ClampVertical();
        if(show)Viewport.ScrollToEnd();
    }
    void Minimize(object sender,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    void Exit(object sender,RoutedEventArgs e)=>Close();
    void KeyAction(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Escape && Details.IsVisible)ToggleMore(this,new RoutedEventArgs());
        else if(e.Key==Key.Escape)WindowState=WindowState.Minimized;
    }
    internal void Capture(string file)
    {
        Shell.Measure(new Size(Width,double.PositiveInfinity));
        Shell.Arrange(new Rect(0,0,Width,Shell.DesiredSize.Height));Shell.UpdateLayout();
        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(Width*2),(int)Math.Ceiling(Shell.ActualHeight*2),192,192,PixelFormats.Pbgra32);
        bitmap.Render(Shell);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream=File.Create(file);
        encoder.Save(stream);
    }
}
