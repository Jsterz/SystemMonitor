using System.IO;
using SystemMonitor.Models;

namespace SystemMonitor.ViewModels;

/// <summary>Represents a single cleanup suggestion with its checked state.</summary>
public sealed class CleanupItemViewModel : ObservableObject
{
  private bool _isChecked;
  private bool _isVisible = true;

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

  /// <summary>Publisher of the item, or empty when unknown or not applicable.</summary>
  public string Publisher => Item.Publisher;

  /// <summary>Whether a publisher is shown for this item.</summary>
  public bool HasPublisher => !string.IsNullOrWhiteSpace(Publisher);

  /// <summary>Formatted memory usage (RAM, plus VRAM in parentheses when present), or empty when the item frees no memory.</summary>
  public string SizeText => CleanupFormat.FormatUsage(Item.SizeBytes, Item.VramBytes);

  /// <summary>Whether the item's process holds VRAM.</summary>
  public bool HasVram => Item.VramBytes > 0;

  /// <summary>Executable file path to reveal in Explorer; null for non-process items or unknown paths.</summary>
  public string? OpenPath => Item.OpenPath;

  /// <summary>Whether an open path was recorded for this item.</summary>
  public bool HasOpenPath => !string.IsNullOrWhiteSpace(OpenPath);

  /// <summary>Whether the recorded open path currently exists on disk.</summary>
  public bool CanOpenPath
  {
    get
    {
      if (!HasOpenPath)
      {
        return false;
      }

      try
      {
        return File.Exists(OpenPath);
      }
      catch
      {
        return false;
      }
    }
  }

  /// <summary>Whether the item is currently shown in a filtered list.</summary>
  public bool IsVisible
  {
    get => _isVisible;
    set => SetProperty(ref _isVisible, value);
  }
}
