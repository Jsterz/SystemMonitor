using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using SystemMonitor.Interop;
using SystemMonitor.Models;
using SystemMonitor.ViewModels;

namespace SystemMonitor;

/// <summary>
/// Colour picker dialog opened from a colour square. Offers the general
/// palette, a Transparent action and a custom section with hex entry plus
/// RGB sliders. Choices are applied live without closing the dialog; OK
/// confirms and Cancel (or closing the window) restores the previous colour.
/// </summary>
public partial class ColorPickerWindow : Window
{
  private const string TransparentHex = "#00000000";
  private bool _updating;
  private string _notifiedHex;

  public ColorPickerWindow(string? initialHex, IReadOnlyList<ColorSwatch> swatches)
  {
    InitializeComponent();
    PaletteItems.ItemsSource = swatches;

    var normalized = OverlayColors.TryNormalizeHex(initialHex, out var parsed)
        ? parsed
        : "#FFFFFF";
    SelectedHex = normalized;
    _notifiedHex = normalized;
    ShowColor(normalized, updateHexBox: true);
  }

  /// <summary>Raised whenever the user picks a different valid colour.</summary>
  public event Action<string>? ColorChanged;

  /// <summary>Normalised hex value currently selected in the dialog.</summary>
  public string SelectedHex { get; private set; }

  protected override void OnSourceInitialized(EventArgs e)
  {
    base.OnSourceInitialized(e);

    try
    {
      var enabled = 1;
      NativeMethods.DwmSetWindowAttribute(
          new WindowInteropHelper(this).Handle,
          NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE,
          ref enabled,
          sizeof(int));
    }
    catch
    {
      // Dark title bars are only available on Windows 10 1809+.
    }

    HexBox.Focus();
    HexBox.SelectAll();
  }

  private void PaletteSwatch_Click(object sender, RoutedEventArgs e)
  {
    if (sender is FrameworkElement { Tag: string hex })
    {
      ChooseColor(hex);
    }
  }

  private void Transparent_Click(object sender, RoutedEventArgs e) => ChooseColor(TransparentHex);

  private void HexBox_TextChanged(object sender, TextChangedEventArgs e)
  {
    if (_updating)
    {
      return;
    }

    if (OverlayColors.TryNormalizeHex(HexBox.Text, out var normalized))
    {
      SelectedHex = normalized;
      ShowColor(normalized, updateHexBox: false);
      HexError.Visibility = Visibility.Collapsed;
      ApplyButton.IsEnabled = true;
      NotifyColor(normalized);
    }
    else
    {
      HexError.Visibility = Visibility.Visible;
      ApplyButton.IsEnabled = false;
    }
  }

  private void ChannelSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
  {
    if (_updating || PreviewSwatch is null || HexBox is null)
    {
      return;
    }

    var red = (byte)Math.Round(RedSlider.Value);
    var green = (byte)Math.Round(GreenSlider.Value);
    var blue = (byte)Math.Round(BlueSlider.Value);
    var hex = $"#{red:X2}{green:X2}{blue:X2}";

    SelectedHex = hex;
    ShowColor(hex, updateHexBox: true);
    HexError.Visibility = Visibility.Collapsed;
    ApplyButton.IsEnabled = true;
    NotifyColor(hex);
  }

  private void Apply_Click(object sender, RoutedEventArgs e)
  {
    if (!OverlayColors.TryNormalizeHex(HexBox.Text, out var normalized))
    {
      HexError.Visibility = Visibility.Visible;
      ApplyButton.IsEnabled = false;
      return;
    }

    SelectedHex = normalized;
    NotifyColor(normalized);
    DialogResult = true;
  }

  private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

  private void ChooseColor(string hex)
  {
    if (!OverlayColors.TryNormalizeHex(hex, out var normalized))
    {
      return;
    }

    SelectedHex = normalized;
    ShowColor(normalized, updateHexBox: true);
    HexError.Visibility = Visibility.Collapsed;
    ApplyButton.IsEnabled = true;
    NotifyColor(normalized);
  }

  private void NotifyColor(string normalized)
  {
    if (normalized == _notifiedHex)
    {
      return;
    }

    _notifiedHex = normalized;
    ColorChanged?.Invoke(normalized);
  }

  private void ShowColor(string normalized, bool updateHexBox)
  {
    var color = OverlayColors.CreateBrush(normalized).Color;

    _updating = true;
    try
    {
      PreviewSwatch.Background = OverlayColors.CreateBrush(normalized);

      if (updateHexBox)
      {
        HexBox.Text = normalized;
      }

      RedSlider.Value = color.R;
      GreenSlider.Value = color.G;
      BlueSlider.Value = color.B;
      RedValue.Text = color.R.ToString(CultureInfo.InvariantCulture);
      GreenValue.Text = color.G.ToString(CultureInfo.InvariantCulture);
      BlueValue.Text = color.B.ToString(CultureInfo.InvariantCulture);
    }
    finally
    {
      _updating = false;
    }
  }
}
