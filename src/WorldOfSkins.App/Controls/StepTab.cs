using System.Windows;

namespace WorldOfSkins.App.Controls;

/// <summary>
/// Number and icon of a step tab of the Studio. The tab styles of each look read them (<c>WosStepTab</c>).
/// </summary>
public static class StepTab
{
    /// <summary>Position of the step, as shown on the tab: <c>1</c> for the first step.</summary>
    public static readonly DependencyProperty NumberProperty =
        DependencyProperty.RegisterAttached("Number", typeof(string), typeof(StepTab), new PropertyMetadata(""));

    /// <summary>Glyph of the step in the icon font (<c>WosIconFont</c>).</summary>
    public static readonly DependencyProperty GlyphProperty =
        DependencyProperty.RegisterAttached("Glyph", typeof(string), typeof(StepTab), new PropertyMetadata(""));

    public static string GetNumber(DependencyObject element) => (string)element.GetValue(NumberProperty);

    public static void SetNumber(DependencyObject element, string value) => element.SetValue(NumberProperty, value);

    public static string GetGlyph(DependencyObject element) => (string)element.GetValue(GlyphProperty);

    public static void SetGlyph(DependencyObject element, string value) => element.SetValue(GlyphProperty, value);
}
