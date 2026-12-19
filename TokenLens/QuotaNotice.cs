using System.Media;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using static TokenLens.I18n;

namespace TokenLens;

internal partial class QuotaNotice : Window
{
    [DllImport("user32.dll")]
    static extern bool FlashWindow(IntPtr window, bool invert);

    readonly DispatcherTimer bell = new() { Interval = TimeSpan.FromSeconds(2.5) };
    int rings;
    internal Alarm Kind { get; }
    internal long ScheduledFor { get; }

    internal QuotaNotice(Alarm kind, Watch state, bool sound = true)
    {
        InitializeComponent();
        Kind = kind;
        ScheduledFor = state.Target;
        long at = kind == Alarm.Due ? state.Target : state.At;
        Timestamp.Text = T("本机时间  ", "Local time  ") + Watch.Local(at).ToString("MM/dd  HH:mm:ss");
        Dismiss.Content = T("我知道了", "Got it");
        Color color;
        string icon;
        switch (kind)
        {
            case Alarm.Due:
                color = Color.FromRgb(255, 195, 118);
                icon = "M 20,9 A 11,11 0 1 1 19.99,9 M 20,13.5 V 20 L 25,23";
                Heading.Text = T("预计重置时间已到", "Estimated reset time reached");
                Summary.Text = T("Tibo 倒计时结束，等待额度恢复", "Tibo countdown ended · Awaiting confirmation");
                Message.Text = T("尚未检测到周额度重置。确认恢复后会再次提醒你。",
                    "No quota reset detected yet. We’ll notify you when it’s confirmed.");
                break;
            case Alarm.Empty:
                color = Color.FromRgb(255, 130, 126);
                icon = "M 20,10 V 22 M 20,28 V 29";
                Heading.Text = T("周额度已用尽", "Weekly quota exhausted");
                Summary.Text = T("剩余 0% · 请检查正在运行的任务", "0% remaining · Check your active tasks");
                Message.Text = T("监测将继续，额度恢复时会再次提醒你。",
                    "Monitoring continues. We’ll notify you when quota returns.");
                if (state.Count > 0 && state.Expires > state.At)
                {
                    var expiry = Watch.Local(state.Expires.Value).ToString("MM/dd HH:mm");
                    Message.Text = T($"可用重置券 {state.Count} 张，最早一张于 {expiry} 到期。",
                        state.Count == 1 ? $"One reset credit available. Expires {expiry}." :
                        $"{state.Count} reset credits available. Earliest expiry {expiry}.");
                }
                break;
            case Alarm.Restored:
                color = Color.FromRgb(98, 227, 189);
                icon = "M 10,20 L 17,27 L 30,13";
                long expected = state.ArmedAt > 0 && state.Restored >= state.ArmedAt ? state.Target : state.OldReset;
                Heading.Text = at < expected ? T("周额度提前重置", "Weekly quota reset early") :
                    T("周额度已重置", "Weekly quota reset");
                Summary.Text = T($"当前可用 {100 - state.Used:0.#}%", $"{100 - state.Used:0.#}% available");
                Message.Text = T("额度已恢复，可以继续之前暂停的任务。",
                    "Quota has been restored. You can resume paused tasks.");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
        Symbol.Data = Geometry.Parse(icon);
        Shell.BorderBrush = new SolidColorBrush(color);
        Title = "TokenLens · " + Heading.Text;
        if (sound)
        {
            Loaded += (_, _) => { Ring(); bell.Start(); };
            bell.Tick += (_, _) => Ring();
            Closed += (_, _) => bell.Stop();
        }
    }

    void Drag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }
    void Acknowledge(object sender, RoutedEventArgs e) => Close();

    void Ring()
    {
        if (!IsVisible || ++rings > 2) { bell.Stop(); return; }
        try
        {
            (Kind == Alarm.Empty ? SystemSounds.Hand : SystemSounds.Exclamation).Play();
            FlashWindow(new WindowInteropHelper(this).Handle, true);
        }
        catch { }
    }
}
