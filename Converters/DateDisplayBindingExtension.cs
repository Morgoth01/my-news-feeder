using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;
using MyNewsFeeder.Services;

namespace MyNewsFeeder.Converters
{
    public sealed class DateDisplayBindingExtension : MarkupExtension, IMultiValueConverter
    {
        public DateDisplayBindingExtension(string path)
        {
            Path = path;
        }

        [ConstructorArgument("path")]
        public string Path { get; }
        public RelativeSource RelativeSource { get; set; }
        public bool DateOnly { get; set; }
        public bool OmitYear { get; set; }
        public bool KeepText { get; set; }
        public string NullText { get; set; } = string.Empty;

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            var dateBinding = new Binding(Path);
            if (RelativeSource != null)
                dateBinding.RelativeSource = RelativeSource;

            // Observe the preference so existing rows update when Settings is saved.
            var binding = new MultiBinding { Mode = BindingMode.OneWay, Converter = this };
            binding.Bindings.Add(dateBinding);
            binding.Bindings.Add(new Binding(nameof(DateDisplay.Format)) { Source = DateDisplay.Current });
            return binding.ProvideValue(serviceProvider);
        }

        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            return values[0] switch
            {
                DateTime date => DateDisplay.Current.FormatDate(date, DateOnly, OmitYear),
                string text when KeepText => text,
                _ => NullText
            };
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }
}