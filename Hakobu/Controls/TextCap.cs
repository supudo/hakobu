namespace Hakobu.Controls;

using System.ComponentModel;

// Caps how far the system text size scales one piece of text, for layouts that can't grow (Play's top bar
// and buttons, the Levels grid numbers, stat panels, screen titles). In XAML or a Style:
// controls:TextCap.Max="1.3". The text then follows the system text size up to Max times its design size,
// never more (and shrinks with a smaller system size, like other text). Other text scales freely and wraps.
public static class TextCap {
    public static readonly BindableProperty MaxProperty =
        BindableProperty.CreateAttached("Max", typeof(double), typeof(TextCap), 0d, propertyChanged: OnMaxChanged);

    // The design size, as set in XAML or code before the cap was applied.
    private static readonly BindableProperty DesignSizeProperty =
        BindableProperty.CreateAttached("DesignSize", typeof(double), typeof(TextCap), 0d);

    private static readonly BindableProperty ApplyingProperty =
        BindableProperty.CreateAttached("Applying", typeof(bool), typeof(TextCap), false);

    public static double GetMax(BindableObject view) => (double)view.GetValue(MaxProperty);

    public static void SetMax(BindableObject view, double value) => view.SetValue(MaxProperty, value);

    // The size a capped text of this design size gets now.
    public static double Size(double designSize, double max) => designSize * Math.Min(TextScale.Factor(), max);

    // Code-built text: label.Capped(1.2) after its FontSize is set.
    public static T Capped<T>(this T view, double max) where T : BindableObject {
        SetMax(view, max);
        return view;
    }

    private static void OnMaxChanged(BindableObject view, object oldValue, object newValue) {
        if (view is not (Label or Button or Span)) {
            return;
        }
        if ((double)oldValue <= 0) {
            ((INotifyPropertyChanged)view).PropertyChanged += OnPropertyChanged;
        }
        Apply(view, read: true);
    }

    private static void OnPropertyChanged(object? sender, PropertyChangedEventArgs e) {
        if (sender is BindableObject view && e.PropertyName == "FontSize" && !(bool)view.GetValue(ApplyingProperty)) {
            Apply(view, read: true);   // code set a new design size
        }
    }

    private static void Apply(BindableObject view, bool read) {
        double max = GetMax(view);
        BindableProperty fontSize, autoScaling;
        switch (view) {
            case Label:
                (fontSize, autoScaling) = (Label.FontSizeProperty, Label.FontAutoScalingEnabledProperty);
                break;
            case Button:
                (fontSize, autoScaling) = (Button.FontSizeProperty, Button.FontAutoScalingEnabledProperty);
                break;
            default:
                (fontSize, autoScaling) = (Span.FontSizeProperty, Span.FontAutoScalingEnabledProperty);
                break;
        }
        if (read) {
            view.SetValue(DesignSizeProperty, (double)view.GetValue(fontSize));
        }
        double design = (double)view.GetValue(DesignSizeProperty);
        if (max <= 0 || design <= 0) {
            return;
        }
        view.SetValue(ApplyingProperty, true);
        try {
            view.SetValue(autoScaling, false);
            view.SetValue(fontSize, Size(design, max));
        } finally {
            view.SetValue(ApplyingProperty, false);
        }
    }
}
