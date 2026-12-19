using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace TokenLens;

// Commit the end value immediately. A new reading can interrupt the transition
// without inheriting animation clocks or waiting for the previous reading.
internal static class Motion
{
    internal static bool Enabled => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;

    internal static void To(IAnimatable target, DependencyProperty property, double start, double end, int ms)
    {
        target.BeginAnimation(property, null);
        ((DependencyObject)target).SetValue(property, end);
        if (Enabled && start != end)
        {
            var animation = new DoubleAnimation(start, end, TimeSpan.FromMilliseconds(ms))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
            target.BeginAnimation(property, animation);
        }
    }

    internal static void Reveal(FrameworkElement element, double x = 0, double y = 4)
    {
        element.BeginAnimation(UIElement.OpacityProperty, null);
        if (!Enabled)
        {
            element.Opacity = 1;
            element.RenderTransform = Transform.Identity;
            return;
        }
        // Keep the base value at zero until the first animation tick. Setting
        // it to one before BeginAnimation can expose a single opaque frame.
        element.Opacity = 0;
        var shift = new TranslateTransform();
        element.RenderTransform = shift;
        To(shift, TranslateTransform.XProperty, x, 0, 185);
        To(shift, TranslateTransform.YProperty, y, 0, 185);
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(145))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        fade.Completed += (_, _) =>
        {
            if (element.RenderTransform != shift) return;
            element.Opacity = 1;
            element.BeginAnimation(UIElement.OpacityProperty, null);
        };
        element.BeginAnimation(UIElement.OpacityProperty, fade);
    }
}

internal sealed class QuotaDial : FrameworkElement
{
    static readonly DependencyProperty LevelProperty = DependencyProperty.Register("Level", typeof(double),
        typeof(QuotaDial), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    static readonly Pen Track = new(new SolidColorBrush(Color.FromRgb(67, 67, 73)), 2.45)
        { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
    Pen progress = Track;
    double requested = -1;
    public QuotaDial() { }

    internal void ShowLevel(double percent, Brush color)
    {
        if (progress.Brush != color)
        {
            progress = new Pen(color, 2.45) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            InvalidateVisual();
        }
        var next = Math.Clamp(percent, 0, 100);
        if (requested == next) return;
        double current = (double)GetValue(LevelProperty);
        if (IsVisible) Motion.To(this, LevelProperty, current, next, requested < 0 ? 460 : 250);
        else SetValue(LevelProperty, next);
        requested = next;
    }

    protected override void OnRender(DrawingContext dc)
    {
        const int count = 60;
        double segments = (double)GetValue(LevelProperty) * count / 100;
        double x = RenderSize.Width / 2, y = RenderSize.Height / 2, outer = Math.Min(x, y) - 1.5;
        for (int i = 0; i < count; i++)
        {
            var angle = (i + 0.5) * Math.Tau / count;
            double dx = Math.Sin(angle), dy = -Math.Cos(angle);
            Point p = new(x + dx * (outer - 6), y + dy * (outer - 6));
            Point q = new(x + dx * outer, y + dy * outer);
            if (i + 1 <= segments) dc.DrawLine(progress, p, q);
            else
            {
                dc.DrawLine(Track, p, q);
                if (i < segments)
                {
                    dc.PushOpacity(segments - i);
                    dc.DrawLine(progress, p, q);
                    dc.Pop();
                }
            }
        }
    }
}

internal sealed class HistoryPlot : FrameworkElement
{
    const int Count = 30;
    static readonly DependencyProperty RevealProperty = DependencyProperty.Register("Reveal", typeof(double),
        typeof(HistoryPlot), new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));
    static readonly Brush Past = new SolidColorBrush(Color.FromRgb(116, 120, 128));
    static readonly Brush Recent = new SolidColorBrush(Color.FromRgb(98, 227, 189));
    static readonly Brush Empty = new SolidColorBrush(Color.FromRgb(62, 62, 68));
    static readonly Brush Selection = new SolidColorBrush(Color.FromRgb(49, 49, 53));
    readonly double[] heights = new double[Count];
    readonly long[] readings = new long[Count];
    bool populated;
    int selected = -1;
    DateTimeOffset instant;

    public HistoryPlot() { }
    internal event Action<string?>? Inspection;

    internal void Display(IReadOnlyList<long> samples, DateTimeOffset now)
    {
        instant = now;
        long maximum = Math.Max(1, samples.Max());
        bool changed = false;
        for (int i = 0; i < Count; i++)
        {
            readings[i] = samples[i];
            double level = (double)samples[i] / maximum;
            if (level != heights[i]) changed = true;
            heights[i] = level;
        }
        if (selected >= 0) Describe();
        if (!changed) return;
        if (!populated && IsVisible) Motion.To(this, RevealProperty, 0, 1, 380);
        populated = true;
        InvalidateVisual();
    }

    void Describe()
    {
        if (selected < 0) { Inspection?.Invoke(null); return; }
        var t = instant.AddMinutes(-60 + selected * 2);
        long count = readings[selected];
        Inspection?.Invoke($"{t:HH:mm} – {t.AddMinutes(2):HH:mm}    {Dashboard.N(count)} {Dashboard.TokenUnit(count)}");
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int i = Math.Clamp((int)(e.GetPosition(this).X * Count / Math.Max(1, ActualWidth)), 0, Count - 1);
        if (i == selected) return;
        selected = i;
        Describe();
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        selected = -1;
        Describe();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        double pitch = ActualWidth / Count, height = ActualHeight, progress = (double)GetValue(RevealProperty);
        if (pitch <= 3 || height < 5) return;
        for (int i = 0; i < Count; i++)
        {
            double x = i * pitch;
            if (i == selected)
                dc.DrawRoundedRectangle(Selection, null, new Rect(x, 0, pitch, height), 2, 2);
            Brush fill = i == selected ? Brushes.White : readings[i] == 0 ? Empty : i >= Count - 5 ? Recent : Past;
            double h = heights[i] == 0 ? 2 : Math.Max(3, heights[i] * (height - 2) * progress);
            for (double y = 0; y < h; y += 6)
            {
                double size = Math.Min(4.5, h - y);
                if (size < 1) break;
                dc.DrawRoundedRectangle(fill, null, new Rect(x + 1.25, height - y - size, pitch - 2.5, size), 1, 1);
            }
        }
    }
}
