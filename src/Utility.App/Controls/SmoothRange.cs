using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;

namespace Utility.App.Controls;

/// <summary>
/// Glides a ProgressBar/Slider (any RangeBase) toward a bound value instead of snapping, the same way
/// <see cref="RingGauge"/> does: each update starts from what is on screen (so a new sample mid-glide never jumps
/// or stacks), the duration scales with the distance, and nothing animates while loading, hidden, or when
/// Windows animations are off. Bind <c>ctl:SmoothRange.Target</c> instead of <c>Value</c>.
/// </summary>
public static class SmoothRange
{
    private static readonly CubicEase EaseOut = CreateEase();

    public static readonly DependencyProperty TargetProperty = DependencyProperty.RegisterAttached(
        "Target", typeof(double), typeof(SmoothRange), new PropertyMetadata(double.NaN, OnTargetChanged));

    public static double GetTarget(DependencyObject element) => (double)element.GetValue(TargetProperty);
    public static void SetTarget(DependencyObject element, double value) => element.SetValue(TargetProperty, value);

    private static void OnTargetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not RangeBase range)
            return;

        var target = e.NewValue is double v && double.IsFinite(v) ? Math.Clamp(v, range.Minimum, range.Maximum) : range.Minimum;
        var onScreen = range.Value; // effective value, including an animation still in flight
        range.BeginAnimation(RangeBase.ValueProperty, null);
        range.Value = target;
        var span = Math.Max(1e-6, range.Maximum - range.Minimum);
        if (!range.IsLoaded || !range.IsVisible || !SystemParameters.ClientAreaAnimation || Math.Abs(target - onScreen) < span * 0.005)
            return;

        // Small changes settle almost at once, large ones glide (100–280 ms), always ease-out.
        var fraction = Math.Clamp(Math.Abs(target - onScreen) / span, 0, 1);
        var ms = 100 + (1 - Math.Pow(1 - fraction, 3)) * 180;
        var animation = new DoubleAnimation(onScreen, target, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = EaseOut,
            FillBehavior = FillBehavior.Stop
        };
        Timeline.SetDesiredFrameRate(animation, 30);
        range.BeginAnimation(RangeBase.ValueProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private static CubicEase CreateEase()
    {
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        easing.Freeze();
        return easing;
    }
}
