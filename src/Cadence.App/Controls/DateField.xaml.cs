using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Cadence.Controls;

/// <summary>An optional day (see <see cref="ViewModels.Ui.ToPicker"/> for the conversion).</summary>
public sealed partial class DateField : UserControl
{
    public static readonly DependencyProperty DateProperty = DependencyProperty.Register(nameof(Date), typeof(object), typeof(DateField),
        new PropertyMetadata(null, (d, e) => ((DateField)d).OnDateChanged()));

    public DateField()
    {
        InitializeComponent();
        Loaded += (_, _) => AutomationProperties.SetName(Picker, AutomationProperties.GetName(this));
    }

    public DateTimeOffset? Date
    {
        get => GetValue(DateProperty) as DateTimeOffset?;
        set => SetValue(DateProperty, value);
    }

    /// <summary>False: there is always a day, so no clear button.</summary>
    public bool CanClear { get; set; } = true;

    private void OnDateChanged()
    {
        if (Picker.Date != Date) Picker.Date = Date;
        ClearButton.Visibility = Date is null || !CanClear ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnPickerDateChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
    {
        if (Date != args.NewDate) Date = args.NewDate;
    }

    private void OnClear(object sender, RoutedEventArgs e)
    {
        Date = null;
        Picker.Focus(FocusState.Programmatic); // the button is gone now
    }
}
