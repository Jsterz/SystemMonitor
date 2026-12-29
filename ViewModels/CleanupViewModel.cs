using System.Collections.ObjectModel;
using SystemMonitor.Models;

namespace SystemMonitor.ViewModels;

/// <summary>Drives the cleanup dialog for a single resource scope.</summary>
public sealed class CleanupViewModel : ObservableObject
{
  private readonly Func<CleanupScope, Task<IReadOnlyList<CleanupItem>>> _scanAsync;
  private readonly Func<IReadOnlyList<CleanupItem>, Task<CleanupResult>> _cleanAsync;
  private bool _isScanning;
  private bool _isCleaning;
  private bool _isFinished;
  private string _statusText = "";

  /// <summary>Creates a cleanup view model for the given scope.</summary>
  public CleanupViewModel(
      CleanupScope scope,
      Func<CleanupScope, Task<IReadOnlyList<CleanupItem>>> scanAsync,
      Func<IReadOnlyList<CleanupItem>, Task<CleanupResult>> cleanAsync)
  {
    Scope = scope;
    _scanAsync = scanAsync;
    _cleanAsync = cleanAsync;
  }

  /// <summary>The resource area being cleaned.</summary>
  public CleanupScope Scope { get; }

  /// <summary>The cleanup items found by the scan.</summary>
  public ObservableCollection<CleanupItemViewModel> Items { get; } = new();

  /// <summary>Dialog title for the scope.</summary>
  public string Title => Scope switch
  {
    CleanupScope.Ram => "Clean up RAM",
    CleanupScope.Vram => "Clean up VRAM",
    CleanupScope.Storage => "Clean up Storage",
    _ => "",
  };

  /// <summary>Dialog subtitle explaining what the scope scans.</summary>
  public string Subtitle => Scope switch
  {
    CleanupScope.Ram =>
        "Scans for fully idle background processes with no window on screen and no audio playing whose unused memory can be released without closing anything. Minimized or hidden apps become eligible after 15 minutes without activity.",
    CleanupScope.Vram =>
        "Scans for fully idle background processes with no window on screen and no audio or video playing that hold video memory, such as local AI models left loaded in VRAM. Minimized or hidden apps become eligible after 15 minutes without activity.",
    CleanupScope.Storage =>
        "Scans your folders for stale temporary files, old downloads, broken shortcuts, empty folders and leftover app data. In-use, recently changed and system items are not shown.",
    _ => "",
  };

  /// <summary>Whether a scan is currently running.</summary>
  public bool IsScanning => _isScanning;

  /// <summary>Whether a cleanup is currently running.</summary>
  public bool IsCleaning => _isCleaning;

  /// <summary>Whether the operation has finished.</summary>
  public bool IsFinished => _isFinished;

  /// <summary>Whether any operation is running.</summary>
  public bool IsBusy => IsScanning || IsCleaning;

  /// <summary>Current status message.</summary>
  public string StatusText => _statusText;

  /// <summary>Number of checked items.</summary>
  public int SelectedCount => Items.Count(i => i.IsChecked);

  /// <summary>Whether all items are checked.</summary>
  public bool AllChecked => Items.Count > 0 && Items.All(i => i.IsChecked);

  /// <summary>Label for the check-all toggle.</summary>
  public string CheckAllLabel => AllChecked ? "Uncheck all" : "Check all";

  /// <summary>Whether the check-all toggle is enabled.</summary>
  public bool CanToggleAll => !IsBusy && !IsFinished && Items.Count > 0;

  /// <summary>Whether cleanup can be started.</summary>
  public bool CanClean => !IsBusy && !IsFinished && SelectedCount > 0;

  /// <summary>Whether the OK/Close button is enabled.</summary>
  public bool CanOk => IsFinished || CanClean;

  /// <summary>Whether the cancel button is enabled.</summary>
  public bool CanCancel => !IsCleaning;

  /// <summary>Label for the OK/Close button.</summary>
  public string OkLabel => IsFinished ? "Close" : "OK";

  /// <summary>Scans the scope for cleanup items.</summary>
  public async Task ScanAsync()
  {
    if (IsBusy)
    {
      return;
    }

    _isScanning = true;
    _statusText = "Scanning…";
    RaiseState();

    try
    {
      var items = await _scanAsync(Scope);
      ClearItems();
      foreach (var item in items)
      {
        var vm = new CleanupItemViewModel(item);
        vm.CheckedChanged += RaiseState;
        Items.Add(vm);
      }

      _statusText = Items.Count == 0
          ? "Nothing to clean was found."
          : $"Found {Items.Count} {(Items.Count == 1 ? "item" : "items")} ({CleanupFormat.FormatBytes(Items.Sum(i => i.Item.SizeBytes))}).";
    }
    catch (Exception ex)
    {
      ClearItems();
      _statusText = $"The scan could not be completed: {ex.Message}";
      _isFinished = true;
    }
    finally
    {
      _isScanning = false;
      RaiseState();
    }
  }

  /// <summary>Checks or unchecks all items.</summary>
  public void ToggleCheckAll()
  {
    if (!CanToggleAll)
    {
      return;
    }

    var check = !AllChecked;
    foreach (var item in Items)
    {
      item.IsChecked = check;
    }

    RaiseState();
  }

  /// <summary>Cleans the checked items.</summary>
  public async Task CleanAsync()
  {
    if (!CanClean)
    {
      return;
    }

    var selected = Items.Where(i => i.IsChecked).Select(i => i.Item).ToList();
    _isCleaning = true;
    _statusText = "Cleaning…";
    RaiseState();

    try
    {
      var result = await _cleanAsync(selected);
      var removed = new HashSet<CleanupItem>(result.RemovedItems);
      foreach (var vm in Items.Where(i => removed.Contains(i.Item)).ToList())
      {
        vm.CheckedChanged -= RaiseState;
        Items.Remove(vm);
      }

      _isFinished = true;
      _statusText = BuildResultText(result);
    }
    catch (Exception ex)
    {
      _isFinished = true;
      _statusText = $"The cleanup could not be completed: {ex.Message}";
    }
    finally
    {
      _isCleaning = false;
      RaiseState();
    }
  }

  /// <summary>Builds the status text describing a cleanup result.</summary>
  internal static string BuildResultText(CleanupResult result)
  {
    if (result.RemovedCount == 0 && result.FailedCount == 0)
    {
      return "Nothing was cleaned.";
    }

    var parts = new List<string>();
    if (result.RemovedCount > 0)
    {
      parts.Add(
          $"Freed {CleanupFormat.FormatBytes(result.FreedBytes)} — removed {result.RemovedCount} {(result.RemovedCount == 1 ? "item" : "items")}.");
    }

    if (result.FailedCount > 0)
    {
      parts.Add($"{result.FailedCount} {(result.FailedCount == 1 ? "item" : "items")} could not be removed.");
    }

    return string.Join(" ", parts);
  }

  private void ClearItems()
  {
    foreach (var vm in Items)
    {
      vm.CheckedChanged -= RaiseState;
    }

    Items.Clear();
  }

  private void RaiseState()
  {
    OnPropertyChanged(nameof(IsScanning));
    OnPropertyChanged(nameof(IsCleaning));
    OnPropertyChanged(nameof(IsFinished));
    OnPropertyChanged(nameof(IsBusy));
    OnPropertyChanged(nameof(StatusText));
    OnPropertyChanged(nameof(SelectedCount));
    OnPropertyChanged(nameof(AllChecked));
    OnPropertyChanged(nameof(CheckAllLabel));
    OnPropertyChanged(nameof(CanToggleAll));
    OnPropertyChanged(nameof(CanClean));
    OnPropertyChanged(nameof(CanOk));
    OnPropertyChanged(nameof(CanCancel));
    OnPropertyChanged(nameof(OkLabel));
  }
}
