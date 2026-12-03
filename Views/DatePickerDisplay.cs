using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using MyNewsFeeder.Models;
using MyNewsFeeder.Services;

namespace MyNewsFeeder.Views
{
    internal static class DatePickerDisplay
    {
        private static readonly DependencyProperty FormatProperty = DependencyProperty.RegisterAttached(
            "Format", typeof(DateDisplayFormat?), typeof(DatePickerDisplay),
            new PropertyMetadata(null, OnFormatChanged));

        public static void ApplyTo(DatePicker picker)
        {
            BindingOperations.SetBinding(picker, FormatProperty, new Binding(nameof(DateDisplay.Format))
            {
                Source = DateDisplay.Current,
                Mode = BindingMode.OneWay
            });
        }

        private static void OnFormatChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
        {
            var picker = (DatePicker)target;
            var language = args.NewValue is DateDisplayFormat.US ? "en-US" : "de-DE";
            picker.SetCurrentValue(DatePicker.SelectedDateFormatProperty, DatePickerFormat.Short);
            picker.Language = XmlLanguage.GetLanguage(language);

            // WPF keeps the old text when only Language changes.
            if (picker.SelectedDate is { } selectedDate)
                picker.SetCurrentValue(DatePicker.TextProperty, DateDisplay.Current.FormatDate(selectedDate, dateOnly: true));
        }
    }
}