using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PadForge.Common.Themes;

namespace PadForge.Views;

public partial class RgbColorDialog : DialogWindow
{
    private bool _syncing = true;
    private Color Picked => Color.FromRgb(Picker.Red, Picker.Green, Picker.Blue);

    internal RgbColorDialog(string title, Color initial)
    {
        InitializeComponent();
        Title = title;
        SetPicker(initial);
        ShowPickerColor();
        _syncing = false;

        foreach (var channel in new[] { ColorPickerControl.RedProperty, ColorPickerControl.GreenProperty, ColorPickerControl.BlueProperty })
        {
            var descriptor = DependencyPropertyDescriptor.FromProperty(channel, typeof(ColorPickerControl));
            descriptor.AddValueChanged(Picker, Picker_Changed);
            Closed += (_, _) => descriptor.RemoveValueChanged(Picker, Picker_Changed);
        }
        Loaded += (_, _) => { HexBox.Focus(); HexBox.SelectAll(); };
    }

    internal static Color? ShowPicker(Window owner, string title, Color initial)
    {
        var dialog = new RgbColorDialog(title, initial);
        if (owner != null) dialog.Owner = owner;
        return dialog.ShowDialog() == true ? dialog.Picked : null;
    }

    private void SetPicker(Color color)
    {
        Picker.Red = color.R;
        Picker.Green = color.G;
        Picker.Blue = color.B;
    }

    private void ShowPickerColor()
    {
        HexBox.Text = ThemeColor.Format(Picked);
        Swatch.Background = new SolidColorBrush(Picked);
        ApplyButton.IsEnabled = true;
    }

    private void Picker_Changed(object sender, System.EventArgs e)
    {
        if (_syncing) return;
        _syncing = true;
        try { ShowPickerColor(); }
        finally { _syncing = false; }
    }

    private void HexBox_Changed(object sender, TextChangedEventArgs e)
    {
        if (_syncing) return;
        ApplyButton.IsEnabled = ThemeColor.TryParse(HexBox.Text, out var color);
        if (!ApplyButton.IsEnabled) return;
        _syncing = true;
        try
        {
            SetPicker(color);
            Swatch.Background = new SolidColorBrush(color);
        }
        finally { _syncing = false; }
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (ApplyButton.IsEnabled) DialogResult = true;
    }
}
