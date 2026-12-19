using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using static TokenLens.Dashboard;
using static TokenLens.I18n;

namespace TokenLens;

public partial class ProjectWindow : Window
{
    static SolidColorBrush BrushOf(string hex)
    {
        var brush=(SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }
    static readonly Brush mint=BrushOf("#62E3BD"), white=BrushOf("#F4F4F5"), secondary=BrushOf("#C5C5CC"),
        muted=BrushOf("#A3A3AB"), dim=BrushOf("#82828B"), active=BrushOf("#1C3330"),
        inset=BrushOf("#1C1C1F"), track=BrushOf("#37373D");
    static readonly double[] ratios=[228,114,72,88,88,88,88,94];
    int range, basis=10, custom=120;
    bool speedOrder, narrow;
    Report? current;
    readonly HashSet<string> expanded=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,ProjectRow> rows=new(StringComparer.OrdinalIgnoreCase);
    readonly Line headers=new(), totals=new(numbers:true);
    bool Animate=>IsVisible && SystemParameters.ClientAreaAnimation;

    internal ProjectWindow()
    {
        InitializeComponent();
        Columns.Children.Add(headers.Grid);
        TotalsRow.Children.Add(totals.Grid);
        var fullNote=Footnote.Text;
        Footnote.ToolTip=fullNote;
        PanelBody.SizeChanged+=(_,_)=>{
            bool compact=PanelBody.ActualWidth<(English?800:700);
            if(narrow==compact)return;
            narrow=compact;
            CustomLabel.Text=narrow?T("预测","Next"):T("自定义时长","Forecast");
            Footnote.Text=narrow?T("项目占本机总量，对话占所属项目用量。","Projects use local totals. Conversations use project totals."):fullNote;
            CustomLabel.Margin=new Thickness(narrow?12:20,0,0,0);
            RenderRows();
        };
        Mark();
    }
    internal void Locate(Window owner)
    {
        var area=SystemParameters.WorkArea;
        Height=Math.Min(Height,Math.Max(380,area.Height-14));
        Width=Math.Min(Width,Math.Max(640,area.Width-12));
        double x=owner.Left-Width-10;
        if(x<area.Left && owner.Left+owner.ActualWidth+Width+10<area.Right)x=owner.Left+owner.ActualWidth+10;
        Left=Math.Max(area.Left+4,Math.Min(area.Right-Width-4,x));
        Top=Math.Max(area.Top+4,Math.Min(area.Bottom-Height-4,owner.Top));
    }

    // Commit the destination first. An interrupted transition continues from its displayed value.
    static void Move(Animatable target,DependencyProperty property,double to,int ms)
    {
        if((double)target.GetAnimationBaseValue(property)==to)return;
        double from=(double)target.GetValue(property);
        target.SetValue(property,to);
        target.BeginAnimation(property,ms==0||from==to?null:Transition(from,to,ms));
    }
    static DoubleAnimation Transition(double from,double to,int ms)=>new(from,to,TimeSpan.FromMilliseconds(ms)){
        EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop
    };
    void SelectSegment(TranslateTransform highlight,int selected,params Button[] buttons)
    {
        for(int i=0;i<buttons.Length;i++)
        {
            var b=buttons[i];
            bool chosen=int.Parse((string)b.Tag)==selected;
            b.Foreground=chosen?mint:secondary;
            b.FontWeight=chosen?FontWeights.SemiBold:FontWeights.Normal;
            b.IsTabStop=chosen;
            AutomationProperties.SetItemStatus(b,chosen?T("已选中","Selected"):"");
            if(chosen)Move(highlight,TranslateTransform.XProperty,i*((FrameworkElement)b.Parent).Width/buttons.Length,Animate?190:0);
        }
    }
    void MoveSegment(object sender,KeyEventArgs e)
    {
        if(e.Key!=Key.Left && e.Key!=Key.Right)return;
        var tabs=((Panel)sender).Children.OfType<Button>().ToArray();
        int i=Array.FindIndex(tabs,b=>b.IsKeyboardFocusWithin);
        if(i<0)return;
        var next=tabs[(i+tabs.Length+(e.Key==Key.Left?-1:1))%tabs.Length];
        next.Focus();
        next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        e.Handled=true;
    }
    void Mark()
    {
        SelectSegment(RangeHighlight,range,TodayTab,PeriodTab,TenTab,HourTab);
        SelectSegment(BasisHighlight,basis,RateTen,RateHour);
        SortLabel.Text=speedOrder?T("按预计增量","By forecast"):T("按实际用量","By usage");
        Sort.ToolTip=speedOrder?T("点击改为按所选时段实际用量排序","Sort by actual usage, highest first")
            :T("点击按未来消耗量从高到低排列","Sort by projected usage, highest first");
        AutomationProperties.SetName(Sort,SortLabel.Text+T("降序排列",", highest first"));
    }
    void SelectRange(object sender,RoutedEventArgs e)
    {
        range=int.Parse((string)((Button)sender).Tag);
        Mark(); RenderRows(); ProjectScroll.ScrollToTop();
    }
    void SelectBasis(object sender,RoutedEventArgs e)
    {
        basis=int.Parse((string)((Button)sender).Tag);
        Mark(); RenderRows();
    }
    void SwitchSort(object sender,RoutedEventArgs e)
    {
        speedOrder=!speedOrder;
        Mark(); RenderRows(); ProjectScroll.ScrollToTop();
    }
    void TimeChanged(object sender,TextChangedEventArgs e)
    {
        if(!IsInitialized||TimeError==null)return;
        if(int.TryParse(Minutes.Text,out var n)&&n>=1&&n<=1440)
        { custom=n;TimeError.Text="";RenderRows(); }
        else TimeError.Text=narrow?"1–1440":T("可填 1–1440","1–1440");
    }
    void SelectTime(object sender,KeyboardFocusChangedEventArgs e)=>Minutes.SelectAll();
    void RestoreTime(object sender,KeyboardFocusChangedEventArgs e)=>Minutes.Text=custom.ToString(CultureInfo.InvariantCulture);
    void CloseKey(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Escape)Close();
        if(e.Key==Key.Enter && Minutes.IsKeyboardFocusWithin){Sort.Focus();e.Handled=true;}
    }
    void DragWindow(object sender,MouseButtonEventArgs e)
    {
        if(e.ButtonState==MouseButtonState.Pressed)DragMove();
    }
    void ClosePanel(object sender,RoutedEventArgs e)=>Close();
    internal void Display(Report report)
    {
        current=report;RenderRows();
    }
    internal void ExpandProject(string name)
    {
        if(current==null || !current.ProjectKeys.TryGetValue(name,out var key))return;
        if(expanded.Add(key))RenderRows(key);
    }
    void ToggleProject(string key)
    {
        if(!expanded.Remove(key))expanded.Add(key);
        RenderRows(key);
    }
    static string Percent(double n,int places)=>n.ToString("F"+places,CultureInfo.InvariantCulture)+"%";
    static string Share(double n)=>n==0?"0%":n<.1?"<0.1%":Percent(n,1);
    static string Clock(DateTimeOffset t,string format="HH:mm:ss")=>t.ToString(format,CultureInfo.InvariantCulture);
    static string Conversations(int n)=>T($"{n} 个对话",n==1?"1 conversation":$"{n} conversations");
    static string Rate(double n)=>n.ToString("N1",CultureInfo.InvariantCulture);
    static string Recent(ProjectUsage item)=>T($"近 10 分钟 {N(item.Ten)}   近 1 小时 {N(item.Hour)}",
        $"Last 10 min {N(item.Ten)}   Last hour {N(item.Hour)}");
    static string Forecast(int minutes,long n)=>T($"再运行 {minutes} 分钟预计新增 {N(n)} Token",
        $"Next {minutes} min · {N(n)} additional tokens");
    static string Qty(long n)=>n==0?"0":Short(n);

    // Each grid owns its text and share bar for the lifetime of the row.
    sealed class Line
    {
        // Reserve room for full values and the four-digit custom duration on narrow displays.
        static readonly double[] minimum=[96,90,56,58,64,64,64,78];
        public readonly Grid Grid=new();
        readonly TextBlock[] cells=new TextBlock[ratios.Length];
        readonly ScaleTransform fill=new(0,1);
        public Line(bool withShare=false,bool numbers=false)
        {
            for(int i=0;i<ratios.Length;i++)
            {
                Grid.ColumnDefinitions.Add(new(){Width=new GridLength(ratios[i],GridUnitType.Star),MinWidth=minimum[i]});
                var cell=cells[i]=new TextBlock {
                    VerticalAlignment=VerticalAlignment.Center,
                    TextAlignment=i==0?TextAlignment.Left:TextAlignment.Right,
                    Margin=new Thickness(i==0?12:0,0,8,0),
                    TextTrimming=TextTrimming.CharacterEllipsis
                };
                // Keep counts legible when large totals or forecasts exceed a narrow column.
                bool numeric=(i==1 || i>=3) && (withShare || numbers);
                if(numeric)cell.TextTrimming=TextTrimming.None;
                FrameworkElement content=numeric
                    ? new Viewbox{Child=cell,StretchDirection=StretchDirection.DownOnly,HorizontalAlignment=HorizontalAlignment.Right}
                    : cell;
                Grid.SetColumn(content,i);
                Grid.Children.Add(content);
            }
            if(!withShare)return;
            cells[2].Margin=new Thickness(0,0,8,4);
            var rail=new Border{Background=track,Height=2,CornerRadius=new CornerRadius(1),
                VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(12,0,8,6),
                Child=new Border{Background=mint,CornerRadius=new CornerRadius(1),RenderTransform=fill}};
            Grid.SetColumn(rail,2);
            Grid.Children.Add(rail);
        }
        public void ShareBar(double percent)=>fill.ScaleX=Math.Clamp(percent/100,0,1);
        public TextBlock Set(int col,string value,Brush ink,string tip,bool bold=false,bool small=false,string? id=null)
        {
            var t=cells[col];
            t.Text=value;t.Foreground=ink;t.ToolTip=tip;
            t.FontSize=small?12:13;
            t.FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal;
            if(id!=null)AutomationProperties.SetAutomationId(t,id);
            return t;
        }
    }

    sealed class ProjectRow
    {
        public readonly Button Toggle;
        public readonly Line Main=new(true), Heading=new();
        public readonly RotateTransform Turn=new(0,8,8);
        public readonly System.Windows.Shapes.Path Chevron;
        public readonly Border DetailLabel,Details;
        public readonly StackPanel Content=new();
        public readonly List<Line> Chats=new();
        public bool Closing;
        public ProjectRow(Style style)
        {
            Chevron=new System.Windows.Shapes.Path
            {
                StrokeThickness=1.5,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
                Width=16,Height=16,Data=Geometry.Parse("M6,4 L10,8 L6,12"),RenderTransform=Turn,
                Margin=new Thickness(8,0,0,0),VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left
            };
            Main.Grid.Children.Add(Chevron);
            Toggle=new Button{Style=style,Content=Main.Grid};
            Heading.Grid.Height=32;
            DetailLabel=new Border{Background=inset,ClipToBounds=true,Child=Heading.Grid};
            Details=new Border{Background=inset,ClipToBounds=true,Child=Content,CornerRadius=new CornerRadius(0,0,6,6)};
        }
        public void ResizeChats(int count)
        {
            while(Chats.Count>count)
            {
                Chats.RemoveAt(Chats.Count-1);
                Content.Children.RemoveAt(Chats.Count);
            }
            while(Chats.Count<count)
            {
                var chat=new Line(true);
                chat.Grid.Height=44;
                Chats.Add(chat);Content.Children.Add(chat.Grid);
            }
        }
    }

    void Reveal(ProjectRow row)
    {
        if(row.Toggle.Parent!=TableRows||ProjectScroll.ViewportHeight<=0)return;
        TableRows.UpdateLayout();
        double y=row.Toggle.TranslatePoint(new Point(),TableRows).Y;
        double height=row.Toggle.ActualHeight+row.DetailLabel.ActualHeight+row.Details.ActualHeight;
        double scroll=ProjectScroll.VerticalOffset;
        if(y<scroll)ProjectScroll.ScrollToVerticalOffset(y);
        else if(y+height>scroll+ProjectScroll.ViewportHeight)
            ProjectScroll.ScrollToVerticalOffset(Math.Min(y,y+height-ProjectScroll.ViewportHeight));
    }
    void UpdateExpansion(ProjectRow row,bool open,bool changed)
    {
        row.Toggle.Background=open?active:Brushes.Transparent;
        row.Chevron.Stroke=open?mint:muted;
        if(!changed && row.Closing)return;
        var ms=changed&&Animate?(open?200:160):0;
        Move(row.Turn,RotateTransform.AngleProperty,open?90:0,ms);
        if(ms==0)
        {
            if(changed)
            {
                row.Closing=false;
                row.DetailLabel.BeginAnimation(MaxHeightProperty,null);
                row.Details.BeginAnimation(MaxHeightProperty,null);
            }
            return;
        }
        bool fresh=open&&!row.Closing;
        row.Closing=!open;
        var first=row.DetailLabel;
        var body=row.Details;
        double h=row.Chats.Count*44;
        var headMotion=Transition(fresh?0:first.ActualHeight,open?32:0,ms);
        var bodyMotion=Transition(fresh?0:body.ActualHeight,open?h:0,ms);
        bodyMotion.Completed+=(_,_)=>{
            if(row.Closing==open)return;
            row.Closing=false;
            if(!open)
            {
                TableRows.Children.Remove(first);
                TableRows.Children.Remove(body);
            }
            else Reveal(row);
        };
        first.BeginAnimation(MaxHeightProperty,headMotion);
        body.BeginAnimation(MaxHeightProperty,bodyMotion);
    }
    void WriteNumbers(Line line,ProjectUsage item,int[] durations,long denominator,string hint,int rank,int conversation=-1)
    {
        bool chat=conversation>=0;
        string key=chat?$"{rank}_{conversation}":rank.ToString();
        long count=item.Amount(range), activity=item.Amount(basis==10?1:2);
        double pct=100d*count/denominator;
        line.Set(1,N(count),chat?secondary:white,hint,!chat,id:(chat?"ChatUsage":"Usage")+key);
        var basisNote=chat?T("按所属项目的同期用量计算","Share of this project in the selected time range")
            :T("按本机的同期用量计算","Share of local usage in the selected time range");
        line.Set(2,Share(pct),white,$"{N(count)} ÷ {N(denominator)} = {Percent(pct,4)}\n{basisNote}",id:(chat?"ChatShare":"Share")+key);
        line.ShareBar(pct);
        string rate=Rate(activity/(double)basis);
        line.Set(3,Qty((long)Math.Round(activity/(double)basis)),activity>0?secondary:dim,
            T($"近 {basis} 分钟平均每分钟 {rate} Token",$"{rate} tokens per minute over the last {basis} min"),id:(chat?"ChatRate":"PerMin")+key);
        for(int j=0;j<durations.Length;j++)
        {
            long n=item.Forecast(durations[j],basis);
            line.Set(4+j,Qty(n),n==0?dim:j==3?mint:secondary,$"{item.Name}\n{Forecast(durations[j],n)}",
                id:(chat?"ChatForecast":"Predict")+key+"_"+j);
        }
    }
    void ConversationRows(ProjectRow group,ProjectUsage project,ProjectUsage[] chats,int rank,int[] durations,long total)
    {
        long count=project.Amount(range);
        var heading=group.Heading;
        var label=heading.Set(0,narrow&&English&&chats.Length>=10?"Conversations":Conversations(chats.Length),muted,
            T("含各对话发起的子代理及后台任务",$"{Conversations(chats.Length)} including their subagents and background tasks."),small:true,id:$"ChatHeader{rank}");
        label.Margin=new Thickness(narrow?12:28,0,0,0);
        heading.Set(1,T("实际 Token","Tokens"),muted,project.Name,small:true);
        heading.Set(2,T("项目内",narrow?"Share":"Project %"),muted,
            T($"对话用量 ÷ {project.Name} 的同期用量",$"Conversation usage ÷ total usage for {project.Name}"),small:true);
        var info=heading.Set(3,T($"按近 {basis} 分钟均速预测新增 Token",$"Additional tokens at the {basis} min average rate"),
            muted,T("对话行已计入项目，不重复计入合计","Conversations are already included in the project total."),small:true);
        Grid.SetColumnSpan(info,5);
        group.ResizeChats(chats.Length);
        for(int i=0;i<chats.Length;i++)
        {
            var chat=chats[i];
            var row=group.Chats[i];
            var used=chat.Amount(range);
            var projectShare=Percent(100d*used/count,2);
            var localShare=Percent(100d*used/total,2);
            string tip=$"{chat.Name}\n"+T($"{N(used)} Token · 占项目 {projectShare} · 占本机 {localShare}\n今天 {N(chat.Today)}  ·  本周期 {N(chat.Period)}",
                $"{N(used)} tokens · {projectShare} of project · {localShare} of local usage\nToday {N(chat.Today)}  ·  This week {N(chat.Period)}")
                +"\n"+Recent(chat);
            var name=row.Set(0,chat.Name,secondary,tip,small:true,id:$"ChatName{rank}_{i}");
            name.Margin=new Thickness(narrow?24:44,0,8,0);
            name.TextWrapping=TextWrapping.Wrap;
            name.MaxHeight=36;
            WriteNumbers(row,chat,durations,count,tip,rank,i);
        }
    }
    ProjectUsage[] Sorted(IEnumerable<ProjectUsage> items)=>items.Where(p=>p.Amount(range)>0)
        .OrderByDescending(p=>speedOrder?p.Amount(basis==10?1:2):p.Amount(range))
        .ThenByDescending(p=>p.Amount(range)).ThenBy(p=>p.Name).ToArray();

    // Leave unchanged controls attached, so an automatic refresh preserves focus and scroll.
    void SyncTable(List<UIElement> desired)
    {
        var children=TableRows.Children;
        var focused=Keyboard.FocusedElement as Button;
        var keep=desired.ToHashSet();
        for(int i=children.Count-1;i>=0;i--)
            if(!keep.Contains(children[i]))children.RemoveAt(i);
        for(int i=0;i<desired.Count;i++)
        {
            var item=desired[i];
            if(i<children.Count && children[i]==item)continue;
            if(item is FrameworkElement {Parent:not null})children.Remove(item);
            children.Insert(i,item);
        }
        if(focused!=null && keep.Contains(focused) && !focused.IsKeyboardFocusWithin)focused.Focus();
    }

    void RenderRows(string? change=null)
    {
        if(current is not Report r)return;
        var list=Sorted(r.Projects);
        long total=list.Sum(p=>p.Amount(range));
        string projectCount=T($"{list.Length} 个项目",list.Length==1?"1 project":$"{list.Length} projects");
        TotalLabel.Text=$"{projectCount}   ·   {N(total)} "+T("Token","tokens");
        Updated.Text=T($"{Clock(r.Now)} 更新",$"Updated {Clock(r.Now)}");
        var reset=DateTimeOffset.FromUnixTimeMilliseconds(r.Reset).ToLocalTime().AddDays(-7);
        bool split=r.Used!=null && r.Reset>0 && reset.Date==r.Now.Date;
        var resetTime=Clock(reset,"HH:mm");
        RangeNote.Text=range switch{
            0 when split=>T(narrow?$"含 {resetTime} 重置前的用量":$"今天 00:00 至今 · 含 {resetTime} 重置前的用量",
                narrow?$"Includes usage before {resetTime} reset":$"Since midnight · Includes usage before the {resetTime} reset"),
            0=>T("今天 00:00 至今 · 本机时间","Since midnight · Local time"),
            3 when r.Used!=null&&r.Reset>0=>T($"本次周额度周期 · {Clock(reset,"MM/dd HH:mm")} 起",$"Since {Clock(reset,"MMM d, HH:mm")} · Local time"),
            3=>T("等待周额度记录","Waiting for weekly usage"),
            _=>$"{Clock(r.Now.AddMinutes(range==1?-10:-60))} – {Clock(r.Now)} · "+T("滚动统计","Rolling")};
        string actual=range switch{1=>T("近 10 分钟","Last 10 min"),2=>T("近 1 小时","Last hour"),3=>T("本周期","This week"),_=>T("今日用量","Today")};
        int[] durations=[10,30,60,custom];
        headers.Set(0,narrow?T("项目与对话","Projects"):T("项目  /  点击展开对话","Project  /  Show conversations"),
            muted,T("子代理的用量已合并到主对话","Subagent usage is included in each parent conversation."),small:true);
        headers.Set(1,actual,muted,T("对应时段的实际 Token 消耗","Tokens used in this time range"),small:true);
        headers.Set(2,T("占比","Share"),muted,T("项目用量 ÷ 同一时段本机总用量","Project usage ÷ total local usage in this time range"),small:true);
        headers.Set(3,T("每分钟","Per min"),muted,T($"近 {basis} 分钟的平均消耗",$"Average tokens per minute over the last {basis} min"),small:true);
        for(int j=0;j<4;j++)headers.Set(4+j,$"+{durations[j]} "+T("分钟","min"),j==3?mint:muted,
            T($"再持续 {durations[j]} 分钟所需的 Token",$"Projected additional tokens in the next {durations[j]} min"),small:true);
        Placeholder.Visibility=list.Length==0?Visibility.Visible:Visibility.Collapsed;
        var desired=new List<UIElement>();
        var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for(int i=0;i<list.Length;i++)
        {
            var p=list[i];
            var key=r.ProjectKeys[p.Name];
            keys.Add(key);
            if(!rows.TryGetValue(key,out var row))
            {
                rows[key]=row=new ProjectRow((Style)Resources["ProjectToggle"]);
                row.Toggle.Click+=(_,_)=>ToggleProject(key);
            }
            bool open=expanded.Contains(key);
            var all=r.Conversations[p.Name];
            int chatCount=all.Count(c=>c.Amount(range)>0);
            string hint=p.Name+"\n"+T($"今天 {N(p.Today)} Token",$"Today {N(p.Today)} tokens");
            string before=N(Math.Max(0,p.Today-p.Period));
            hint+="\n"+(split?T($"重置前 {before}   重置后 {N(p.Period)}",$"Before reset {before}   After reset {N(p.Period)}")
                :T($"本周期 {N(p.Period)}",$"This week {N(p.Period)}"));
            hint+="\n"+Recent(p);
            string action=open?T("收起","Collapse"):T("展开","Expand");
            string countNote=Conversations(chatCount);
            var pos=row.Main.Set(0,narrow?p.Name:$"{i+1:00}   {p.Name}",open?mint:white,
                hint+"\n"+T($"{countNote}，点击{action}",$"{countNote} · {action}"),open,id:"Project"+i);
            pos.Margin=new Thickness(28,0,8,0);
            pos.TextWrapping=narrow?TextWrapping.Wrap:TextWrapping.NoWrap;
            pos.LineHeight=16;
            pos.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
            pos.MaxHeight=36;
            WriteNumbers(row.Main,p,durations,total,hint,i);
            AutomationProperties.SetAutomationId(row.Toggle,"ToggleProject"+i);
            AutomationProperties.SetName(row.Toggle,$"{action} {p.Name} · {countNote}");
            desired.Add(row.Toggle);
            if(open)ConversationRows(row,p,Sorted(all),i,durations,total);
            UpdateExpansion(row,open,change==key);
            if(open||row.Closing)
            {
                desired.Add(row.DetailLabel);
                desired.Add(row.Details);
            }
        }
        foreach(var removed in rows.Keys.Where(k=>!keys.Contains(k)).ToArray())rows.Remove(removed);
        SyncTable(desired);
        if(!Animate && change!=null && expanded.Contains(change) && rows.TryGetValue(change,out var revealed))
            Reveal(revealed);
        totals.Set(0,T("合计","Total"),white,T("仅汇总当前列表","Only the projects shown are counted."),true);
        totals.Set(1,N(total),white,T("所选范围总计","Total for this time range"),true,id:"SumActual");
        totals.Set(2,total>0?"100%":"—",white,T("各行占比独立四舍五入","Shares are rounded individually."),true);
        long speed=list.Sum(p=>p.Amount(basis==10?1:2));
        totals.Set(3,Qty((long)Math.Round(speed/(double)basis)),white,Rate(speed/(double)basis)+T(" Token / 分钟"," tokens per minute"),true);
        for(int j=0;j<4;j++)
        {
            long n=list.Sum(p=>p.Forecast(durations[j],basis));
            totals.Set(4+j,Qty(n),j==3?mint:white,Forecast(durations[j],n),true,id:"SumPredict"+j);
        }
    }
    internal void Capture(string file)
    {
        PanelBody.Measure(new Size(Width,Height));PanelBody.Arrange(new Rect(0,0,Width,Height));PanelBody.UpdateLayout();
        var image=new RenderTargetBitmap((int)(Width*1.5),(int)(Height*1.5),144,144,PixelFormats.Pbgra32);
        image.Render(PanelBody);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream=File.Create(file);encoder.Save(stream);
    }
}
