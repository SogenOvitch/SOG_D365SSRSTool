using System.Windows;
using System.Windows.Controls;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Controls;

/// <summary>The zoom of the design and of the preview: a slider between minus and plus buttons (<see cref="ZoomSteps"/>).</summary>
public partial class ZoomBar : UserControl
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(ZoomBar), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty MinimumProperty =
        DependencyProperty.Register(nameof(Minimum), typeof(double), typeof(ZoomBar), new PropertyMetadata(0.25));

    public static readonly DependencyProperty MaximumProperty =
        DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(ZoomBar), new PropertyMetadata(4.0));

    public static readonly DependencyProperty SliderWidthProperty =
        DependencyProperty.Register(nameof(SliderWidth), typeof(double), typeof(ZoomBar), new PropertyMetadata(110.0));

    public static readonly DependencyProperty SliderToolTipProperty =
        DependencyProperty.Register(nameof(SliderToolTip), typeof(object), typeof(ZoomBar));

    public ZoomBar()
    {
        InitializeComponent();
    }

    /// <summary>1 = 100 %.</summary>
    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public double SliderWidth
    {
        get => (double)GetValue(SliderWidthProperty);
        set => SetValue(SliderWidthProperty, value);
    }

    public object? SliderToolTip
    {
        get => GetValue(SliderToolTipProperty);
        set => SetValue(SliderToolTipProperty, value);
    }

    private void ZoomOut_Click(object sender, RoutedEventArgs e) => Value = ZoomSteps.Out(Value, Minimum);

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => Value = ZoomSteps.In(Value, Maximum);
}
