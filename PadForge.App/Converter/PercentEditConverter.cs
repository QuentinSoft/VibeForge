using System;
using System.Globalization;
using System.Windows.Data;
using PadForge.Common;

namespace PadForge.Converters
{
    /// <summary>Rounds only text committed by the UI. The source-to-target
    /// direction never writes back or changes the stored numeric type.</summary>
    public sealed class PercentEditConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is double d && !double.IsFinite(d)) return string.Empty;
            if (value is float f && !float.IsFinite(f)) return string.Empty;
            if (value is string text && PercentEdit.TryRead(text, culture, out decimal parsed))
                return PercentEdit.Format(parsed, culture);
            return value is IFormattable number ? number.ToString("0.##", culture) : string.Empty;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is not string text || !PercentEdit.TryRead(text, culture, out decimal percent)) return Binding.DoNothing;
            Type type = Nullable.GetUnderlyingType(targetType) ?? targetType;
            if (type == typeof(string)) return PercentEdit.Format(percent, culture);
            if (PercentEdit.IsIntegral(type) && percent != decimal.Truncate(percent)) return Binding.DoNothing;
            try
            {
                if (type == typeof(double) || type == typeof(float) || type == typeof(decimal) || PercentEdit.IsIntegral(type))
                    return System.Convert.ChangeType(percent, type, culture);
            }
            catch (OverflowException) { }
            return Binding.DoNothing;
        }
    }
}
