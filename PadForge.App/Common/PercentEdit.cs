using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace PadForge.Common
{
    /// <summary>UI-only precision for percentage editors. No conversion or
    /// quantization is performed in the input engine or while reading a profile.</summary>
    public static class PercentEdit
    {
        public static readonly DependencyProperty MaxDecimalsProperty = DependencyProperty.RegisterAttached(
            "MaxDecimals", typeof(int), typeof(PercentEdit), new PropertyMetadata(-1, OnMaxDecimalsChanged));

        public static int GetMaxDecimals(DependencyObject target) => (int)target.GetValue(MaxDecimalsProperty);
        public static void SetMaxDecimals(DependencyObject target, int value) => target.SetValue(MaxDecimalsProperty, value);

        internal static bool IsIntegral(Type type)
        {
            if (type == null) return false;
            type = Nullable.GetUnderlyingType(type) ?? type;
            return type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) || type == typeof(ushort)
                || type == typeof(int) || type == typeof(uint) || type == typeof(long) || type == typeof(ulong);
        }

        internal static string Format(decimal percent, CultureInfo culture)
            => percent.ToString("0.##", culture);

        // The binding's own culture governs separators. Grouping and exponents
        // are deliberately not accepted: e.g. a comma must never turn 0,5 into 5.
        internal static bool IsEditingText(string text, int decimals, CultureInfo culture)
        {
            if (text == null) return false;
            var number = culture.NumberFormat;
            if (text.StartsWith(number.NegativeSign, StringComparison.Ordinal))
                text = text.Substring(number.NegativeSign.Length);
            else if (text.StartsWith(number.PositiveSign, StringComparison.Ordinal))
                text = text.Substring(number.PositiveSign.Length);
            string[] parts = text.Split(new[] { number.NumberDecimalSeparator }, StringSplitOptions.None);
            if (parts.Length > 2 || (parts.Length == 2 && (decimals == 0 || parts[1].Length > decimals))) return false;
            return parts.All(part => part.All(c => c >= '0' && c <= '9'));
        }

        internal static bool TryRead(string text, CultureInfo culture, out decimal percent)
        {
            percent = 0;
            // A programmatic/automation edit may not pass PreviewTextInput, so
            // also cap committed precision here, independent of the UI filter.
            if (!IsEditingText(text, int.MaxValue, culture)
                || !decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, culture, out percent))
                return false;
            percent = decimal.Round(percent, 2, MidpointRounding.AwayFromZero);
            return true;
        }

        private static void OnMaxDecimalsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not TextBox box) return;
            if ((int)e.OldValue >= 0)
            {
                box.PreviewTextInput -= OnPreviewTextInput;
                box.PreviewKeyDown -= OnPreviewKeyDown;
                box.LostKeyboardFocus -= OnLostKeyboardFocus;
                DataObject.RemovePastingHandler(box, OnPaste);
            }
            if ((int)e.NewValue >= 0)
            {
                box.PreviewTextInput += OnPreviewTextInput;
                box.PreviewKeyDown += OnPreviewKeyDown;
                box.LostKeyboardFocus += OnLostKeyboardFocus;
                DataObject.AddPastingHandler(box, OnPaste);
            }
        }

        private static CultureInfo Culture(TextBox box)
        {
            var explicitCulture = box.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.ConverterCulture;
            if (explicitCulture != null) return explicitCulture;
            try { return box.Language.GetSpecificCulture(); }
            catch (InvalidOperationException) { return CultureInfo.InvariantCulture; }
        }

        private static int Decimals(TextBox box)
        {
            int max = Math.Clamp(GetMaxDecimals(box), 0, 2);
            var expression = box.GetBindingExpression(TextBox.TextProperty);
            // Integral settings still use their original precision. Byte-to-
            // percentage and fraction-to-percentage converters are exceptions.
            if (expression?.ParentBinding.Converter is PadForge.Converters.PercentEditConverter
                && expression.ResolvedSource is object source && !string.IsNullOrEmpty(expression.ResolvedSourcePropertyName)
                && IsIntegral(TypeDescriptor.GetProperties(source)[expression.ResolvedSourcePropertyName]?.PropertyType))
                return 0;
            return max;
        }

        private static bool CanInsert(TextBox box, string inserted)
        {
            if (inserted == null) return false;
            string candidate = box.Text.Remove(box.SelectionStart, box.SelectionLength).Insert(box.SelectionStart, inserted);
            return IsEditingText(candidate, Decimals(box), Culture(box));
        }

        private static void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            if (sender is TextBox box && !CanInsert(box, e.Text)) e.Handled = true;
        }

        private static void OnPaste(object sender, DataObjectPastingEventArgs e)
        {
            if (sender is not TextBox box) return;
            string text = e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText)
                ? e.SourceDataObject.GetData(DataFormats.UnicodeText) as string
                : e.SourceDataObject.GetData(DataFormats.Text) as string;
            if (!CanInsert(box, text)) e.CancelCommand();
        }

        private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (sender is not TextBox box || box.GetBindingExpression(TextBox.TextProperty) is not BindingExpression binding) return;
            if (e.Key == Key.Enter)
            {
                // Do not write the rounded display of an untouched profile value.
                if (binding.IsDirty) binding.UpdateSource();
                binding.UpdateTarget();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                binding.UpdateTarget();
                e.Handled = true;
            }
        }

        private static void OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (sender is not TextBox box || box.GetBindingExpression(TextBox.TextProperty) is not BindingExpression binding) return;
            // WPF's normal LostFocus binding commit runs first. Refresh its
            // canonical value (including clamps/rounding) without forcing a write.
            box.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (!box.IsKeyboardFocusWithin && ReferenceEquals(box.GetBindingExpression(TextBox.TextProperty), binding))
                    binding.UpdateTarget();
            }));
        }
    }
}
