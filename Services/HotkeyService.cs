using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using SystemMonitor.Interop;

namespace SystemMonitor.Services;

public sealed class HotkeyService : IDisposable
{
  public const int ToggleOverlayId = 0x534D;
  public const int SwitchMonitorId = 0x534E;
  public const int SwitchPositionId = 0x534F;

  private sealed class Registration
  {
    public uint Modifiers;
    public uint VirtualKey;
    public bool Registered;
  }

  private readonly HwndSource _source;
  private readonly Dictionary<int, Registration> _hotkeys = new();
  private bool _disposed;

  public HotkeyService()
  {
    var parameters = new HwndSourceParameters("SystemMonitorHotkeyWindow")
    {
      Width = 0,
      Height = 0,
      PositionX = 0,
      PositionY = 0,
      WindowStyle = 0,
      ExtendedWindowStyle = NativeMethods.WS_EX_TOOLWINDOW
    };

    _source = new HwndSource(parameters);
    _source.AddHook(WndProc);
  }

  /// <summary>Raised with the id of the hotkey that was pressed.</summary>
  public event EventHandler<int>? Pressed;

  public bool TryRegister(int id, uint modifiers, uint virtualKey, out string? error)
  {
    if (_disposed)
    {
      error = "Hotkey service is shutting down.";
      return false;
    }

    var hadPrevious = _hotkeys.TryGetValue(id, out var previous) && previous.Registered;

    Unregister(id);

    if (!NativeMethods.RegisterHotKey(
            _source.Handle,
            id,
            modifiers | NativeMethods.MOD_NOREPEAT,
            virtualKey))
    {
      var code = Marshal.GetLastWin32Error();
      error = code == NativeMethods.ERROR_HOTKEY_ALREADY_REGISTERED
          ? "That key combination is already registered by another application."
          : $"Windows could not register that hotkey (error {code}).";

      previous ??= new Registration();

      if (hadPrevious)
      {
        if (NativeMethods.RegisterHotKey(
                _source.Handle,
                id,
                previous.Modifiers | NativeMethods.MOD_NOREPEAT,
                previous.VirtualKey))
        {
          previous.Registered = true;
        }
      }

      _hotkeys[id] = previous;
      return false;
    }

    _hotkeys[id] = new Registration
    {
      Modifiers = modifiers,
      VirtualKey = virtualKey,
      Registered = true
    };

    error = null;
    return true;
  }

  private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
  {
    if (msg == NativeMethods.WM_HOTKEY)
    {
      var id = wParam.ToInt32();

      if (_hotkeys.ContainsKey(id))
      {
        Pressed?.Invoke(this, id);
        handled = true;
      }
    }

    return IntPtr.Zero;
  }

  private void Unregister(int id)
  {
    if (_hotkeys.TryGetValue(id, out var registration) && registration.Registered)
    {
      try
      {
        NativeMethods.UnregisterHotKey(_source.Handle, id);
      }
      catch
      {
        // Ignore.
      }

      registration.Registered = false;
    }
  }

  public void Dispose()
  {
    if (_disposed)
    {
      return;
    }

    _disposed = true;

    foreach (var id in _hotkeys.Keys.ToList())
    {
      Unregister(id);
    }

    _source.RemoveHook(WndProc);
    _source.Dispose();
  }
}

public static class HotkeyFormatter
{
  public static string Format(uint modifiers, uint virtualKey)
  {
    var parts = new List<string>(5);

    if ((modifiers & NativeMethods.MOD_CONTROL) != 0)
    {
      parts.Add("Ctrl");
    }

    if ((modifiers & NativeMethods.MOD_ALT) != 0)
    {
      parts.Add("Alt");
    }

    if ((modifiers & NativeMethods.MOD_SHIFT) != 0)
    {
      parts.Add("Shift");
    }

    if ((modifiers & NativeMethods.MOD_WIN) != 0)
    {
      parts.Add("Win");
    }

    parts.Add(KeyName(virtualKey));
    return string.Join(" + ", parts);
  }

  public static string KeyName(uint virtualKey)
  {
    var key = KeyInterop.KeyFromVirtualKey(unchecked((int)virtualKey));

    return key switch
    {
      Key.None => "None",
      Key.D0 => "0",
      Key.D1 => "1",
      Key.D2 => "2",
      Key.D3 => "3",
      Key.D4 => "4",
      Key.D5 => "5",
      Key.D6 => "6",
      Key.D7 => "7",
      Key.D8 => "8",
      Key.D9 => "9",
      Key.NumPad0 => "Num 0",
      Key.NumPad1 => "Num 1",
      Key.NumPad2 => "Num 2",
      Key.NumPad3 => "Num 3",
      Key.NumPad4 => "Num 4",
      Key.NumPad5 => "Num 5",
      Key.NumPad6 => "Num 6",
      Key.NumPad7 => "Num 7",
      Key.NumPad8 => "Num 8",
      Key.NumPad9 => "Num 9",
      Key.OemPlus => "+",
      Key.OemMinus => "-",
      Key.OemComma => ",",
      Key.OemPeriod => ".",
      Key.OemQuestion => "/",
      Key.OemSemicolon => ";",
      Key.OemQuotes => "'",
      Key.OemOpenBrackets => "[",
      Key.OemCloseBrackets => "]",
      Key.OemPipe => "\\",
      Key.OemTilde => "`",
      Key.Return => "Enter",
      Key.Escape => "Esc",
      Key.Space => "Space",
      Key.Back => "Backspace",
      Key.Delete => "Delete",
      Key.Insert => "Insert",
      Key.PageUp => "Page Up",
      Key.PageDown => "Page Down",
      Key.Home => "Home",
      Key.End => "End",
      Key.Left => "Left",
      Key.Right => "Right",
      Key.Up => "Up",
      Key.Down => "Down",
      Key.PrintScreen => "Print Screen",
      Key.Scroll => "Scroll Lock",
      Key.Pause => "Pause",
      Key.Capital => "Caps Lock",
      Key.NumLock => "Num Lock",
      _ => key.ToString()
    };
  }
}
