using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Globalization;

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
        ServerStatus.Text=failures>0?"接口重试中 · 读本机日志":
            watch.LastServer>0?$"账号核对  {Local(watch.LastServer):HH:mm:ss}":"正在核对额度";
        ServerStatus.Foreground=failures>0?Amber:(Brush)Resources["Quiet"];
        ServerStatus.ToolTip="本机每 3 秒扫描，空闲时也会向官方客户端只读查询账号周额度。";
        Coupon.Text=watch.Count==0?"无可用重置券":watch.Count>0?$"重置券   {watch.Count} 张":"重置券 · 待核对";
        CouponExpiry.Text=watch.Count>0 && watch.Expires>now?$"{Local(watch.Expires.Value):MM/dd  HH:mm} 到期":"";
        Coupon.ToolTip=CouponExpiry.ToolTip=watch.Expires>now?$"本机时间 {Local(watch.Expires.Value):yyyy/MM/dd HH:mm:ss} 截止兑换。点击试算收益。":"仅查阅，不自动使用。";
        UpdateCountdown(now);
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
            CountdownLabel.Text=overdue?"Tibo 重置已超时":"Tibo 重置倒计时";
            CountdownTarget.Text=(overdue?"原定 ":"预计 ")+target.ToString("MM/dd  HH:mm");
            CountdownTime.Text=time;
            CountdownTime.Foreground=overdue?Amber:(Brush)Resources["Mint"];
            CountdownBand.Background=overdue?LateSurface:Highlight;
            CountdownTarget.ToolTip=$"本机时间  {target:yyyy/MM/dd HH:mm zzz}";
            System.Windows.Automation.AutomationProperties.SetName(CountdownBand,
                $"{CountdownLabel.Text} {CountdownTarget.Text} {time}，点击修改");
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
            Warning.Text="暂时无法读取日志，正在重试"; Warning.Visibility=Visibility.Visible;
            Stamp.Text="读取异常"; Indicator.Fill=Amber;
        }
        finally{busy=false;}
    }
    internal static string N(long n)=>n.ToString("N0",CultureInfo.InvariantCulture);
    internal static string Short(long n)=> n>=100000000 ? $"{n/1e8:0.##} 亿" : n>=10000 ? $"{n/1e4:0.#} 万" : N(n);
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
        QuotaLink.Text=quota?"收起试算":"用券试算";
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
        ShowAll.Text=projectWindow==null?$"全部项目  {count}":"收起排行";
        Leader.Text=first?.Name??"今天暂无消耗";
        LeaderUsage.Text=first==null?"":Short(first.Today);
        LeaderShare.Text=first==null||r.Today==0?"":$"{100d*first.Today/r.Today:0.#}%";
        OpenProjects.ToolTip=first==null?"展开项目排行":$"{first.Name}   {N(first.Today)} Token\n占本机今日用量的 {100d*first.Today/r.Today:0.00}%，含重置前用量。点击查看全部。";
        if(previous!=null)projectWindow?.Display(previous);
    }
    static DateTimeOffset Local(long ms)=>DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime();
    static string Duration(double m)
    {
        if(m<=0)return "已用尽";
        if(m<1)return "不足 1 分";
        if(m>=1440*30)return "超 30 天";
        int min=(int)Math.Round(m);
        if(min>=1440)return $"{min/1440} 天 {min%1440/60} 时";
        if(min>=60)return $"{min/60} 时 {min%60:D2} 分";
        return $"{min} 分钟";
    }
    static void Prediction(Report r,double? minutes,TextBlock span,TextBlock end)
    {
        string a="—",b="待采样";
        if(r.Left==0){a="已用尽";b="等待重置";}
        else if(minutes is double m)
        {
            if(m*60000 >= r.Reset-r.Now.ToUnixTimeMilliseconds())
            {
                a=Duration((r.Reset-r.Now.ToUnixTimeMilliseconds())/60000d);
                b="先重置";
            }
            else
            {
                var t=r.Now.AddMinutes(Math.Round(m));
                string day=(t.Date-r.Now.Date).Days switch{0=>"今天",1=>"明天",_=>t.ToString("MM/dd")};
                a=Duration(m);b=day+" "+t.ToString("HH:mm");
            }
        }
        else if(r.Remaining is not null){a="暂无消耗";b="—";}
        span.Text=a;end.Text=b;
        span.ToolTip=end.ToolTip=b=="先重置"?"按此速度，本周期内不会用完。这里显示距离重置的时间。":"按对应时段的平均每分钟 Token 数外推";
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
        string notice=r.Errors>0 && !Zstd.Available?$"{r.Errors} 份日志未读。压缩历史需要默认路径的 Git for Windows。":
            r.Errors>0?$"{r.Errors} 份日志未完整读取，统计可能偏低":
            r.Used==null?"尚无有效周额度，等待 Codex 更新":
            stale?$"上次额度快照  {Local(r.LastQuota):MM/dd HH:mm}  ·  等待更新":"";
        Warning.Text=notice;Warning.Visibility=notice.Length==0?Visibility.Collapsed:Visibility.Visible;
        Stamp.ToolTip=failures>0?ServerStatus.Text:r.LastQuota==0 ? "本地扫描时间" : $"上次额度快照  {Local(r.LastQuota):MM/dd HH:mm:ss}";
        ResetLabel.Text=r.Used!=null && r.Reset>0 ? $"周重置  {Local(r.Reset):MM/dd  HH:mm}":"等待新周期时间";
        Percent.Text=r.Left.HasValue?$"{r.Left:0.#}%":"—";
        Percent.Foreground=r.Left<=25?main:(Brush)Resources["Paper"];
        Percent.ToolTip=r.Used.HasValue?$"账号周额度已用 {r.Used:0.#}%  ·  {ResetLabel.Text}":"无有效快照";
        Dial.ShowLevel(r.Left??0,main);
        Estimated.Text=r.Remaining.HasValue?$"≈ {Short(r.Remaining.Value)} Token":"等待用量样本";
        Estimated.FontSize=r.Remaining.HasValue?20:15;
        Hero.ToolTip=r.Remaining.HasValue?$"预计剩余 {N(r.Remaining.Value)} Token，按{r.Basis}的用量与额度变化估算。":"积累足够额度变化后估算 Token 余额";
        WeekLabel.Text=r.Used.HasValue?$"本周期已用  ·  {r.Used:0.#}%":"本周期已用";
        Week.Text=r.Used!=null?N(r.Week):"—";
        Lifetime.Text=r.Pending>0?$"汇总中 · 还剩 {r.Pending} 份":N(r.Lifetime);
        Today.Text=N(r.Today);Hour.Text=N(r.Hour);Ten.Text=N(r.Ten);

        Scope.Text=$"本机全部会话  ·  含缓存  ·  {r.Active} 路活跃";
        Scope.ToolTip="活跃数为近 10 分钟有新增用量的会话数，包含子代理";
        Graph.Display(r.Bars,r.Now);
        Prediction(r,r.Minutes10,TimeTen,EndTen);Prediction(r,r.Minutes60,TimeHour,EndHour);
        Source.Text=$"本机 {N(r.Files)} 份会话日志，按新增 Token 汇总。近 10 分钟包含在近 1 小时内。";
        Breakdown.Text=r.Used.HasValue&&r.Reset>0?$"本周期从 {Local(r.Reset).AddDays(-7):MM/dd HH:mm} 起，含缓存 {N(r.Cached)}，扣除缓存后 {N(r.Week-r.Cached)}。":"等待下一次账号额度快照。";
        Basis.Text=r.Remaining.HasValue && r.CalibrationPoints>0?$"{r.Basis}内观测到 {Short(r.CalibrationTokens)} Token，额度下降 {r.CalibrationPoints:0.#} 个百分点，据此折算余额。":"额度数据不足时不预测剩余 Token。";
        ContextInfo.Text=r.Capacity>0?$"最近主会话 {Local(r.ContextTime):HH:mm} 的上下文约余 {N(Math.Max(0,r.Capacity-r.Context))} / {N(r.Capacity)}，与周额度分开。":"";
        Title=r.Left.HasValue?$"Codex · 周额度剩余 {r.Left:0.#}% · Token":"Codex · Token 用量";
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
        Pin.ToolTip=Topmost?"已置顶 · 点击取消":"未置顶 · 点击置顶";
        System.Windows.Automation.AutomationProperties.SetName(Pin,(string)Pin.ToolTip);
    }
    void ToggleCompact(object sender,RoutedEventArgs e)=>SwitchMode();
    internal void SwitchMode()
    {
        compact=!compact;
        Shrink.ToolTip=compact?"展开全部数据":"切换精简模式";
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
        MoreLabel.Text=show?"收起说明":"统计说明";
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
