using System;
using System.Globalization;
using System.Linq;
using System.Windows.Data;
using System.Xml.Linq;
using PadForge.Common;
using PadForge.Converters;
using Xunit;

namespace PadForge.Tests
{
    public class PercentEditTests
    {
        private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
        private static readonly CultureInfo Nl = CultureInfo.GetCultureInfo("nl-NL");
        private readonly PercentEditConverter _converter = new();

        [Theory]
        [InlineData(12.345678901234, "12.35")]
        [InlineData(0.10000000000000002, "0.1")]
        [InlineData(-8.1251, "-8.13")]
        [InlineData(100.0, "100")]
        [InlineData(0.0, "0")]
        public void FormattingIsDisplayOnly(double stored, string expected)
        {
            Assert.Equal(expected, (string)_converter.Convert(stored, typeof(string), null, En));
            // Converting the same stored value for display does not normalize the model.
            Assert.Equal(expected, (string)_converter.Convert(stored, typeof(string), null, En));
        }

        [Theory]
        [InlineData("", true)]
        [InlineData("-", true)]
        [InlineData(".", true)]
        [InlineData("-0.01", true)]
        [InlineData("10.12", true)]
        [InlineData("10.123", false)]
        [InlineData("10.1.2", false)]
        [InlineData("1,234", false)]
        [InlineData("1e2", false)]
        [InlineData("NaN", false)]
        [InlineData("Infinity", false)]
        public void TypingAndPasteAllowAtMostTwoDecimals(string text, bool expected)
            => Assert.Equal(expected, PercentEdit.IsEditingText(text, 2, En));

        [Fact]
        public void DecimalSeparatorMatchesTheBindingCulture()
        {
            Assert.True(PercentEdit.IsEditingText("12,34", 2, Nl));
            Assert.False(PercentEdit.IsEditingText("12.34", 2, Nl));
            Assert.Equal("12,34", (string)_converter.Convert(12.34, typeof(string), null, Nl));
            Assert.Equal(12.34, (double)_converter.ConvertBack("12,34", typeof(double), null, Nl));
        }

        [Fact]
        public void ManualCommitRoundsOnlyTheTypedValueAndPreservesTheTargetType()
        {
            Assert.Equal(12.35, (double)_converter.ConvertBack("12.345678", typeof(double), null, En));
            Assert.Equal(-12.35f, (float)_converter.ConvertBack("-12.345678", typeof(float), null, En));
            Assert.Equal(99, (int)_converter.ConvertBack("99", typeof(int), null, En));
            Assert.Same(Binding.DoNothing, _converter.ConvertBack("99.12", typeof(int), null, En));
            Assert.Same(Binding.DoNothing, _converter.ConvertBack("1,001", typeof(double), null, En));
            Assert.Same(Binding.DoNothing, _converter.ConvertBack("NaN", typeof(double), null, En));
            Assert.False(PercentEdit.IsEditingText("99.1", 0, En));
        }

        [Fact]
        public void ByteAndFractionPercentKeepExistingStorageUnits()
        {
            var fraction = new PadForge.Views.FractionToPercentConverter();
            Assert.Equal(0.1235, (double)fraction.ConvertBack("12.345678", typeof(double), null, En), 12);
            // The slider path remains a double/fraction: no engine-side rounding.
            Assert.Equal(0.123456789, (double)fraction.ConvertBack(12.3456789, typeof(double), null, En), 12);
            var byteConverter = new BytePercentConverter();
            Assert.Equal(BytePercentConverter.ToByte(12.35), (byte)byteConverter.ConvertBack("12.345678", typeof(byte), null, En));
        }

        [Theory]
        [InlineData("PadPage.xaml")]
        [InlineData("ExtrasPage.xaml")]
        [InlineData("SettingsPage.xaml")]
        [InlineData("KeyboardScreenDialog.xaml")]
        public void PercentFieldsWithUnitLabelsUseTheSharedBehaviorAndFixedWidths(string file)
        {
            XNamespace common = "clr-namespace:PadForge.Common";
            var page = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Views", file));
            var fields = page.Descendants().Where(e => e.Name.LocalName is "TextBox" or "NumberBox")
                .Where(e => e.ElementsAfterSelf().FirstOrDefault() is XElement next
                    && next.Name.LocalName == "TextBlock"
                    && ((string)next.Attribute("Text") is "%" or "%/s")).ToArray();
            Assert.NotEmpty(fields);
            foreach (var field in fields)
            {
                Assert.Contains((string)field.Attribute(common + "PercentEdit.MaxDecimals"), new[] { "0", "2" });
                if (field.Name.LocalName == "TextBox")
                    Assert.True(double.Parse((string)field.Attribute("Width"), CultureInfo.InvariantCulture) >= 72);
                else
                    Assert.Equal("0", (string)field.Attribute("MaxDecimalPlaces"));
            }
        }
    }
}
