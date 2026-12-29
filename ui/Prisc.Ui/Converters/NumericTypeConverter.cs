using System;
using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;

namespace Prisc.UI.Converters
{
    /// <summary>
    /// Bridges ScrollableUrsaSpinner (double? Value) and the int/double settings properties
    /// (decision table #53). Convert: numeric setting → double?; ConvertBack: double? → the
    /// setting's type (per Type.GetTypeCode, as used by SettingsControlFactory).
    /// </summary>
    public class NumericTypeConverter : IValueConverter
    {
        private readonly bool _nullMeansZero;
        private bool _explicitBlank;

        // The default stays unchanged for all existing users. Only recording resolution caps
        // use blank as an alternate presentation of the underlying unlimited (zero) value.
        public NumericTypeConverter() : this(false) { }
        public NumericTypeConverter(bool nullMeansZero) => _nullMeansZero = nullMeansZero;

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value == null)
                return null;

            try
            {
                double number = System.Convert.ToDouble(value, culture);
                // The binding may immediately echo the model's zero after a manual clear.
                // Retain that explicit blank only in this field's converter instance, without
                // persisting another setting or hiding an ordinary visible zero by default.
                if (_nullMeansZero)
                {
                    if (number == 0 && _explicitBlank)
                        return null;
                    if (number != 0)
                        _explicitBlank = false;
                }
                return (double?)number;
            }
            catch
            {
                return AvaloniaProperty.UnsetValue;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value == null)
            {
                if (!_nullMeansZero)
                    return AvaloniaProperty.UnsetValue;
                _explicitBlank = true;
                value = 0;
            }
            else if (_nullMeansZero)
                _explicitBlank = false;

            var type = Nullable.GetUnderlyingType(targetType) ?? targetType;

            try
            {
                return System.Convert.ChangeType(value, type, culture);
            }
            catch
            {
                return AvaloniaProperty.UnsetValue;
            }
        }
    }
}
