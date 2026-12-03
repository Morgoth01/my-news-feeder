using System;
using System.ComponentModel;
using System.Globalization;
using MyNewsFeeder.Models;

namespace MyNewsFeeder.Services
{
    internal sealed class DateDisplay : INotifyPropertyChanged
    {
        public static DateDisplay Current { get; } = new DateDisplay();

        private DateDisplayFormat _format;

        public DateDisplayFormat Format
        {
            get => _format;
            set
            {
                if (_format == value)
                    return;

                _format = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Format)));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public string FormatDate(DateTime date, bool dateOnly = false, bool omitYear = false)
        {
            var pattern = Format == DateDisplayFormat.US
                ? (omitYear ? "MM/dd" : "MM/dd/yyyy")
                : (omitYear ? "dd.MM." : "dd.MM.yyyy");

            return date.ToString(dateOnly ? pattern : pattern + " HH:mm", CultureInfo.InvariantCulture);
        }
    }
}