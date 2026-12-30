using SystemMonitor.Models;

namespace SystemMonitor.ViewModels;

/// <summary>Represents a single cleanup suggestion with its checked state.</summary>
public sealed class CleanupItemViewModel : ObservableObject
{
  private bool _isChecked;

  /// <summary>Creates a view model for the given cleanup item.</summary>
  public CleanupItemViewModel(CleanupItem item)
  {
    Item = item;
  }

  /// <summary>The underlying cleanup item.</summary>
  public CleanupItem Item { get; }

  /// <summary>Whether the user selected this item for cleanup.</summary>
  public bool IsChecked
  {
    get => _isChecked;
    set
    {
      if (SetProperty(ref _isChecked, value))
      {
        CheckedChanged?.Invoke();
      }
    }
  }

  /// <summary>Raised when <see cref="IsChecked"/> changes.</summary>
  public event Action? CheckedChanged;

  /// <summary>Short user-facing title.</summary>
  public string Title => Item.Title;

  /// <summary>User-facing explanation of what the action does.</summary>
  public string Description => Item.Description;

  /// <summary>Formatted memory usage (RAM, plus VRAM in parentheses when present), or empty when the item frees no memory.</summary>
  public string SizeText => CleanupFormat.FormatUsage(Item.SizeBytes, Item.VramBytes);
}
