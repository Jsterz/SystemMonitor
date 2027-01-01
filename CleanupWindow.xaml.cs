using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using SystemMonitor.Models;
using SystemMonitor.Services;
using SystemMonitor.ViewModels;

namespace SystemMonitor;

/// <summary>Themed cleanup dialog for RAM, VRAM and storage scopes.</summary>
public partial class CleanupWindow : Window
{
  private readonly CleanupViewModel _viewModel;

  private CleanupWindow(CleanupScope scope)
  {
    InitializeComponent();
    _viewModel = new CleanupViewModel(
        scope,
        target => Task.Run(() => CleanupScanService.Scan(target, DateTime.UtcNow)),
        selected => Task.Run(() => CleanupService.Execute(selected)));
    DataContext = _viewModel;
    Title = _viewModel.Title;
    SourceInitialized += (_, _) => WindowTheme.ApplyTitleBar(this);
    Loaded += async (_, _) => await _viewModel.ScanAsync();
  }

  /// <summary>Shows the cleanup dialog owned by <paramref name="owner"/> for the given scope.</summary>
  public static void Show(Window owner, CleanupScope scope)
  {
    var window = new CleanupWindow(scope) { Owner = owner };
    window.ShowDialog();
  }

  private void CheckAll_Click(object sender, RoutedEventArgs e)
  {
    _viewModel.ToggleCheckAll();
  }

  private async void Ok_Click(object sender, RoutedEventArgs e)
  {
    if (_viewModel.IsFinished)
    {
      Close();
      return;
    }

    await _viewModel.CleanAsync();
  }

  private void Cancel_Click(object sender, RoutedEventArgs e)
  {
    Close();
  }

  private void OpenPath_Click(object sender, RoutedEventArgs e)
  {
    string? path = (sender as FrameworkElement)?.Tag as string;
    if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
    {
      return;
    }

    try
    {
      Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
    }
    catch
    {
    }
  }

  private void CleanupWindow_PreviewKeyDown(object sender, KeyEventArgs e)
  {
    if (e.Key == Key.Escape && _viewModel.CanCancel)
    {
      e.Handled = true;
      Close();
    }
  }
}
