using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Automation;
using static TokenLens.Dashboard;

namespace TokenLens;

public partial class ProjectWindow : Window
{
    static SolidColorBrush BrushOf(string hex)
    {
        var x=(SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        x.Freeze();return x;
    }
    static readonly Brush green=BrushOf("#60E2BF"),blue=BrushOf("#AFCCFF"),white=BrushOf("#E6EDF8"),
        muted=BrushOf("#A6B7CE"),normal=BrushOf("#1A2534"),active=BrushOf("#235048"),line=BrushOf("#222E3D"),
        stripe=BrushOf("#141F2B"),dim=BrushOf("#73869F");
    int range=0, basis=10, custom=120;
    bool speedOrder;
    Report? current;
    readonly HashSet<string> expanded=new(StringComparer.OrdinalIgnoreCase);
    static readonly Brush subrow=BrushOf("#142332"),subalt=BrushOf("#172938"),subline=BrushOf("#355873");
    static readonly double[] ratios={220,111,66,92,91,91,91,95};
    internal ProjectWindow()
    {
        InitializeComponent();
        Mark();
    }
    internal void Locate(Window owner)
    {
        var area=SystemParameters.WorkArea;
        double x=owner.Left-Width-10;
        if(x<area.Left && owner.Left+owner.ActualWidth+Width+10<area.Right)x=owner.Left+owner.ActualWidth+10;
        Height=Math.Min(Height,Math.Max(380,area.Height-14));
        Width=Math.Min(Width,Math.Max(640,area.Width-12));
        Left=Math.Max(area.Left+4,Math.Min(area.Right-Width-4,x));
        Top=Math.Max(area.Top+4,Math.Min(area.Bottom-Height-4,owner.Top));
    }
    static void Paint(Button b,bool chosen)
    {
        b.Foreground=chosen?green:muted;
        b.Background=chosen?active:normal;
        b.FontWeight=chosen?FontWeights.SemiBold:FontWeights.Normal;
    }
    void Mark()
    {
        foreach(var b in new[]{TodayTab,PeriodTab,TenTab,HourTab})Paint(b,int.Parse((string)b.Tag)==range);
        foreach(var b in new[]{RateTen,RateHour})Paint(b,int.Parse((string)b.Tag)==basis);
        Sort.Content=speedOrder?"按预计增量 ↓":"按实际用量 ↓";
        Sort.ToolTip=speedOrder?"点击改为按所选时段实际用量排序":"点击按未来消耗量从高到低排列";
    }
    void SelectRange(object sender,RoutedEventArgs e){range=int.Parse((string)((Button)sender).Tag);ProjectScroll.ScrollToTop();Mark();RenderRows();}
    void SelectBasis(object sender,RoutedEventArgs e){basis=int.Parse((string)((Button)sender).Tag);Mark();RenderRows();}
    void SwitchSort(object sender,RoutedEventArgs e){speedOrder=!speedOrder;ProjectScroll.ScrollToTop();Mark();RenderRows();}
    void TimeChanged(object sender,TextChangedEventArgs e)
    {
        if(!IsInitialized||TimeError==null)return;
        if(int.TryParse(Minutes.Text,out var n)&&n>=1&&n<=1440)
        { custom=n;TimeError.Text="";RenderRows(); }
        else TimeError.Text="可填 1–1440";
    }
    void SelectTime(object sender,KeyboardFocusChangedEventArgs e)=>Minutes.SelectAll();
    void RestoreTime(object sender,KeyboardFocusChangedEventArgs e)=>Minutes.Text=custom.ToString();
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
        if(expanded.Remove(key))RenderRows();
        else { expanded.Add(key); RenderRows(key); }
    }
    static string Share(double n)=>n==0?"0%":n<.1?"<0.1%":$"{n:0.0}%";
    static string Qty(long n)=>n==0?"0":Short(n);

    static Grid MakeGrid()
    {
        var grid=new Grid();
        foreach(double w in ratios) grid.ColumnDefinitions.Add(new(){Width=new GridLength(w,GridUnitType.Star)});
        return grid;
    }
    static TextBlock Cell(Grid grid,int column,string value,Brush ink,string tooltip,bool bold=false,bool title=false,string? key=null)
    {
        var item=new TextBlock {Text=value,Foreground=ink,VerticalAlignment=VerticalAlignment.Center,
            TextAlignment=column==0?TextAlignment.Left:TextAlignment.Right,
            FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI"),
            FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
            Margin=new Thickness(column==0?10:1,0,7,0),FontSize=title?12:13,
            TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=tooltip};
        if(key!=null)AutomationProperties.SetAutomationId(item,key);
        Grid.SetColumn(item,column);grid.Children.Add(item);
        return item;
    }
    void ConversationRows(ProjectUsage project,ProjectUsage[] chats,int rank,int[] durations,long total)
    {
        long projectCount=project.Amount(range);
        var heading=MakeGrid();
        var label=Cell(heading,0,$"对话明细  ·  {chats.Length} 个",blue,"含该对话发起的子代理及后台任务",true,true,$"ChatHeader{rank}");
        label.Margin=new Thickness(29,0,0,0);
        Cell(heading,1,"实际 Token",muted,project.Name,title:true);
        Cell(heading,2,"项目内",blue,$"该对话用量 ÷ {project.Name} 的同期用量",true,true);
        var info=Cell(heading,3,$"按近 {basis} 分钟均速预测新增 Token",muted,"对话行已计入项目，不重复计入合计",title:true);
        Grid.SetColumnSpan(info,5);
        TableRows.Children.Add(new Border{Child=heading,Height=29,Background=subrow,BorderBrush=subline,BorderThickness=new Thickness(3,0,0,0)});
        for(int k=0;k<chats.Length;k++)
        {
            var chat=chats[k];
            var row=MakeGrid();
            long used=chat.Amount(range), activity=chat.Amount(basis==10?1:2);
            double pct=100d*used/projectCount;
            string tag=$"{rank}_{k}";
            string hint=$"{chat.Name}\n{N(used)} Token · 占项目 {pct:0.00}% · 占本机 {100d*used/total:0.00}%\n今天 {N(chat.Today)}  ·  本周期 {N(chat.Period)}\n近 10 分钟 {N(chat.Ten)}  ·  近 1 小时 {N(chat.Hour)}";
            var title=Cell(row,0,chat.Name,white,hint,key:"ChatName"+tag);
            title.Margin=new Thickness(30,0,4,4);
            title.FontSize=12;
            title.TextWrapping=TextWrapping.Wrap;title.MaxHeight=36;
            var bar=new Border {Height=2,CornerRadius=new CornerRadius(1),Background=blue,Opacity=.75,
                Width=Math.Max(1,175*pct/100),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(30,0,0,3)};
            row.Children.Add(bar);
            Cell(row,1,N(used),white,hint,key:"ChatUsage"+tag);
            Cell(row,2,Share(pct),blue,$"{N(used)} ÷ {N(projectCount)} = {pct:0.0000}%\n按所属项目的同期用量计算",true,key:"ChatShare"+tag);
            Cell(row,3,Qty((long)Math.Round(activity/(double)basis)),activity==0?dim:muted,hint,key:"ChatRate"+tag);
            for(int j=0;j<4;j++)
            {
                long value=chat.Forecast(durations[j],basis);
                Cell(row,4+j,Qty(value),value==0?dim:j==3?green:blue,$"{chat.Name}\n再跑 {durations[j]} 分钟预计新增 {N(value)} Token",key:$"ChatForecast{tag}_{j}");
            }
            TableRows.Children.Add(new Border{Height=44,Background=k%2==0?subalt:subrow,Child=row,
                BorderBrush=subline,BorderThickness=new Thickness(3,0,0,k+1==chats.Length?1:0)});
        }
    }
    void RenderRows(string? reveal=null)
    {
        if(current is not Report r)return;
        var list=r.Projects.Where(p=>p.Amount(range)>0)
            .OrderByDescending(p=>speedOrder?p.Amount(basis==10?1:2):p.Amount(range))
            .ThenByDescending(p=>p.Amount(range)).ThenBy(p=>p.Name).ToArray();
        long total=list.Sum(p=>p.Amount(range));
        TotalLabel.Text=$"{list.Length} 个项目   ·   合计 {N(total)} Token";
        Updated.Text=r.Now.ToString("HH:mm:ss")+" 更新";
        var reset=DateTimeOffset.FromUnixTimeMilliseconds(r.Reset).ToLocalTime().AddDays(-7);
        bool split=r.Used!=null && r.Reset>0 && reset.Date==r.Now.Date;
        RangeNote.Text=range switch{
            0=>split?$"今天 00:00 至今 · 含 {reset:HH:mm} 重置前的用量":"今天 00:00 至今 · 本机时间",
            3=>r.Used!=null&&r.Reset>0?$"本次周额度周期 · {reset:MM/dd HH:mm} 起":"等待周额度记录",
            _=>$"{r.Now.AddMinutes(range==1?-10:-60):HH:mm:ss} – {r.Now:HH:mm:ss} · 滚动统计"};
        string actual=range switch{1=>"近 10 分钟",2=>"近 1 小时",3=>"本周期",_=>"今日用量"};
        int[] durations=[10,30,60,custom];
        var h=MakeGrid();
        Cell(h,0,"项目  /  点击展开对话",muted,"子代理的用量已合并到主对话",title:true);
        Cell(h,1,actual,white,"对应时段的实际 Token 消耗",title:true);
        Cell(h,2,"占比",green,"项目用量 ÷ 同一时段本机总用量",title:true);
        Cell(h,3,"每分钟",muted,$"近 {basis} 分钟的平均消耗",title:true);
        for(int j=0;j<4;j++)Cell(h,4+j,$"+{durations[j]} 分钟",j==3?green:blue,$"再持续 {durations[j]} 分钟所需的 Token",title:true);
        Columns.Children.Clear();Columns.Children.Add(h);
        Placeholder.Visibility=list.Length==0?Visibility.Visible:Visibility.Collapsed;
        double scroll=ProjectScroll.VerticalOffset;
        double y=0;
        TableRows.Children.Clear();
        for(int i=0;i<list.Length;i++)
        {
            var p=list[i];
            long count=p.Amount(range), activity=p.Amount(basis==10?1:2);
            var grid=MakeGrid();
            double percent=100d*count/total;
            string hint=p.Name+$"\n今天 {N(p.Today)} Token";
            hint+=split?$"\n重置前 {N(Math.Max(0,p.Today-p.Period))}   重置后 {N(p.Period)}":$"\n本周期 {N(p.Period)}";
            hint+=$"\n近 10 分钟 {N(p.Ten)}   近 1 小时 {N(p.Hour)}";
            var key=r.ProjectKeys[p.Name];
            bool open=expanded.Contains(key);
            var chats=r.Conversations[p.Name].Where(c=>c.Amount(range)>0)
                .OrderByDescending(c=>speedOrder?c.Amount(basis==10?1:2):c.Amount(range))
                .ThenByDescending(c=>c.Amount(range)).ThenBy(c=>c.Name).ToArray();
            var arrow=new System.Windows.Shapes.Path{Stroke=open?green:muted,StrokeThickness=1.6,
                Data=Geometry.Parse(open?"M 0,1 L 4,5 L 8,1":"M 1,0 L 5,4 L 1,8"),Margin=new Thickness(10,0,0,2),
                VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left};
            grid.Children.Add(arrow);
            var pos=Cell(grid,0,$"{i+1:00}   {p.Name}",i==0||open?green:white,hint+$"\n{chats.Length} 个对话，点击"+(open?"收起":"展开"),i==0||open,key:"Project"+i);
            pos.Margin=new Thickness(24,0,4,3);
            var bar=new Border{Height=2,Background=i==0?green:blue,Opacity=.78,CornerRadius=new CornerRadius(1),Width=Math.Max(1,190*percent/100),
                HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(34,0,0,3)};
            bar.Margin=new Thickness(47,0,0,3);
            bar.Width=Math.Max(1,160*percent/100);
            grid.Children.Add(bar);
            Cell(grid,1,N(count),white,hint,true,key:"Usage"+i);
            Cell(grid,2,Share(percent),green,$"{percent:0.0000}% · 分母为 {N(total)} Token",true,key:"Share"+i);
            Cell(grid,3,Qty((long)Math.Round(activity/(double)basis)),activity>0?muted:dim,$"近 {basis} 分钟平均每分钟 {activity/(double)basis:N1} Token",key:"PerMin"+i);
            for(int j=0;j<4;j++)
            {
                long n=p.Forecast(durations[j],basis);
                Cell(grid,4+j,Qty(n),n==0?dim:j==3?green:blue,$"{p.Name}\n再运行 {durations[j]} 分钟预计新增 {N(n)} Token",j==3,key:$"Predict{i}_{j}");
            }
            var button=new Button{Style=(Style)Resources["ProjectToggle"],Content=grid,
                Background=open?active:i%2==0?Brushes.Transparent:stripe};
            AutomationProperties.SetAutomationId(button,"ToggleProject"+i);
            AutomationProperties.SetName(button,$"{(open?"收起":"展开")} {p.Name} · {chats.Length} 个对话");
            button.Click+=(_,_)=>ToggleProject(key);
            TableRows.Children.Add(button);
            double height=37+(open?29+44*chats.Length:0);
            if(open)
            {
                ConversationRows(p,chats,i,durations,total);
                if(key==reveal && ProjectScroll.ViewportHeight>0)
                {
                    if(y<scroll)scroll=y;
                    else if(y+height>scroll+ProjectScroll.ViewportHeight)
                        scroll=Math.Min(y,y+height-ProjectScroll.ViewportHeight);
                }
            }
            y+=height;
        }
        ProjectScroll.ScrollToVerticalOffset(scroll);
        var sum=MakeGrid();
        Cell(sum,0,"合计  /  所列项目",green,"仅汇总当前列表",true);
        Cell(sum,1,N(total),white,"所选范围总计",true,key:"SumActual");
        Cell(sum,2,total>0?"100%":"—",green,"各行占比独立四舍五入",true);
        long speed=list.Sum(p=>p.Amount(basis==10?1:2));
        Cell(sum,3,Qty((long)Math.Round(speed/(double)basis)),white,$"{speed/(double)basis:N1} Token / 分钟",true);
        for(int j=0;j<4;j++)
        {
            long n=list.Sum(p=>p.Forecast(durations[j],basis));
            Cell(sum,4+j,Qty(n),j==3?green:white,$"再运行 {durations[j]} 分钟合计预计新增 {N(n)} Token",true,key:"SumPredict"+j);
        }
        TotalsRow.Children.Clear();TotalsRow.Children.Add(sum);
    }
    internal void Capture(string file)
    {
        PanelBody.Measure(new Size(Width,Height));PanelBody.Arrange(new Rect(0,0,Width,Height));PanelBody.UpdateLayout();
        var image=new RenderTargetBitmap((int)(Width*1.5),(int)(Height*1.5),144,144,PixelFormats.Pbgra32);
        image.Render(PanelBody);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream=File.Create(file);encoder.Save(stream);
    }
}
