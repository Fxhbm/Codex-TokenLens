using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using System.IO;

namespace TokenLens;
internal sealed class QuotaNotice : Window
{
    [DllImport("user32.dll")]
    static extern bool FlashWindow(IntPtr window,bool invert);
    readonly bool empty;
    readonly DispatcherTimer bell=new(){ Interval=TimeSpan.FromSeconds(2.5) };
    int rings;
    internal QuotaNotice(Alarm kind, Watch state)
    {
        empty=kind==Alarm.Empty;
        bool early=state.At<(state.ArmedAt>0 && state.Restored>=state.ArmedAt?state.Target:state.OldReset);
        var color=empty?Color.FromRgb(255,126,108):Color.FromRgb(83,232,186);
        var accent=new SolidColorBrush(color);
        Title=empty?"Codex 周额度已用尽":"Codex 周额度已重置";
        Width=520;Height=292;
        Topmost=true;WindowStyle=WindowStyle.None;AllowsTransparency=true;
        ResizeMode=ResizeMode.NoResize;Background=Brushes.Transparent;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        ShowActivated=false;ShowInTaskbar=true;
        FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");
        var stack=new StackPanel{Margin=new Thickness(24,21,24,20)};
        void Label(string s,Brush b,int size,bool bold,int margin=0)
        {
            stack.Children.Add(new TextBlock {Text=s,Foreground=b,FontSize=size,
                FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
                HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,margin,0,0)});
        }
        Label($"CODEX    /    额度提醒      {Watch.Local(state.At):HH:mm:ss}  本机时间",accent,15,true);
        Label(empty?"周额度已用尽":early?"周额度提前重置":"周额度已重置",Brushes.White,34,true,14);
        Label(empty?"剩余 0% · 请检查正在运行的任务":$"现在可用 {100-state.Used:0.#}%  ·  可继续使用",accent,20,true,6);
        string message=empty?"尚未检测到额度恢复，监测将继续。":"已检测到额度恢复，请检查暂停的任务。";
        if(empty && state.Count>0 && state.Expires>state.At)
            message=$"可用重置券 {state.Count} 张，最近一张 {Watch.Local(state.Expires.Value):MM/dd HH:mm} 到期。";
        Label(message,new SolidColorBrush(Color.FromRgb(191,207,226)),14,false,12);
        var ok=new Button{Content="我知道了",Background=accent,BorderThickness=new Thickness(0),Foreground=new SolidColorBrush(Color.FromRgb(16,30,36)),
            Width=230,Height=43,FontSize=16,FontWeight=FontWeights.SemiBold,Cursor=Cursors.Hand,Margin=new Thickness(0,22,0,0)};
        ok.Click+=(_,_)=>Close();stack.Children.Add(ok);
        Content=new Border{BorderThickness=new Thickness(4),BorderBrush=accent, CornerRadius=new CornerRadius(18),
            Background=new SolidColorBrush(empty?Color.FromRgb(46,23,30):Color.FromRgb(12,39,40)),Child=stack};
        MouseLeftButtonDown+=(_,e)=>{ if(e.ButtonState==MouseButtonState.Pressed) DragMove();};
        Loaded+=(_,_)=>{ Ring();bell.Start(); };
        bell.Tick+=(_,_)=>Ring();Closed+=(_,_)=>bell.Stop();
    }
    void Ring()
    {
        if(!IsVisible || ++rings>2){bell.Stop();return;}
        try
        {
            (empty?SystemSounds.Hand:SystemSounds.Exclamation).Play();
            FlashWindow(new WindowInteropHelper(this).Handle,true);
        }catch{ }
    }
    internal void Preview(string file)
    {
        var panel=(Border)Content;
        panel.Measure(new Size(Width,Height));panel.Arrange(new Rect(0,0,Width,Height));panel.UpdateLayout();
        var image=new RenderTargetBitmap(1040,584,192,192,PixelFormats.Pbgra32);
        image.Render(panel);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream=File.Create(file);encoder.Save(stream);
    }
}
