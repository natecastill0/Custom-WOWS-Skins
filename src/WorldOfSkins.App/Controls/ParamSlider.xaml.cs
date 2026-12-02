using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace WorldOfSkins.App.Controls;

/// <summary>Labeled slider that shows its formatted value.</summary>
public partial class ParamSlider : UserControl
{
    public static readonly DependencyProperty LabelProperty =
        DependencyProperty.Register(nameof(Label), typeof(string), typeof(ParamSlider), new PropertyMetadata(""));

    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(nameof(Value), typeof(double), typeof(ParamSlider),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((ParamSlider)d).UpdateDisplay()));

    public static readonly DependencyProperty MinimumProperty =
        DependencyProperty.Register(nameof(Minimum), typeof(double), typeof(ParamSlider), new PropertyMetadata(0.0, OnRangeChanged));

    public static readonly DependencyProperty MaximumProperty =
        DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(ParamSlider), new PropertyMetadata(1.0, OnRangeChanged));

    public static readonly DependencyProperty StepProperty =
        DependencyProperty.Register(nameof(Step), typeof(double), typeof(ParamSlider), new PropertyMetadata(0.0, OnRangeChanged));

    public static readonly DependencyProperty FormatProperty =
        DependencyProperty.Register(nameof(Format), typeof(string), typeof(ParamSlider),
            new PropertyMetadata("%", (d, _) => ((ParamSlider)d).UpdateDisplay()));

    public static readonly DependencyProperty DisplayValueProperty =
        DependencyProperty.Register(nameof(DisplayValue), typeof(string), typeof(ParamSlider), new PropertyMetadata(""));

    public ParamSlider()
    {
        InitializeComponent();
        ApplyRange();
        UpdateDisplay();
    }

    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }

    /// <summary>Snap interval. Zero disables snapping.</summary>
    public double Step { get => (double)GetValue(StepProperty); set => SetValue(StepProperty, value); }

    /// <summary>"%" shows a percentage. Any other text is a numeric format string.</summary>
    public string Format { get => (string)GetValue(FormatProperty); set => SetValue(FormatProperty, value); }

    public string DisplayValue { get => (string)GetValue(DisplayValueProperty); private set => SetValue(DisplayValueProperty, value); }

    private static void OnRangeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((ParamSlider)d).ApplyRange();

    private void ApplyRange()
    {
        if (Slider is null) return;
        double range = Math.Max(1e-9, Maximum - Minimum);
        Slider.SmallChange = Step > 0 ? Step : range / 100;
        Slider.LargeChange = Step > 0 ? Step : range / 10;
        Slider.TickFrequency = Step > 0 ? Step : range / 10;
        Slider.IsSnapToTickEnabled = Step > 0;
    }

    private void UpdateDisplay()
    {
        DisplayValue = Format == "%"
            ? (Value * 100).ToString("0", CultureInfo.CurrentCulture) + "%"
            : Value.ToString(Format, CultureInfo.CurrentCulture);
    }
}
