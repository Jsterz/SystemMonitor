using System.Drawing;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace SystemMonitor.Services;

public sealed class TrayIconService : IDisposable
{
  private readonly Dispatcher _dispatcher;
  private readonly Forms.NotifyIcon _notifyIcon;
  private readonly Forms.ContextMenuStrip _menu;
  private readonly Font _menuFont;
  private readonly Font _settingsFont;
  private readonly Forms.ToolStripMenuItem _toggleItem;
  private readonly Icon _icon;
  private readonly IntPtr _iconHandle;
  private bool _overlayVisible;
  private bool _firstMinimizeNoticeShown;
  private bool _disposed;

  public TrayIconService(Dispatcher dispatcher)
  {
    _dispatcher = dispatcher;

    var (icon, handle) = IconFactory.CreateTrayIcon();
    _icon = icon;
    _iconHandle = handle;

    _menuFont = new Font("Segoe UI", 9f);
    _settingsFont = new Font(_menuFont, FontStyle.Bold);

    var menu = new Forms.ContextMenuStrip
    {
      BackColor = Color.FromArgb(26, 26, 26),
      ForeColor = Color.White,
      ShowImageMargin = false,
      Renderer = new Forms.ToolStripProfessionalRenderer(new DarkColorTable()),
      Font = _menuFont
    };
    _menu = menu;

    var settingsItem = new Forms.ToolStripMenuItem("Open SystemMonitor")
    {
      Font = _settingsFont
    };
    settingsItem.Click += (_, _) => Raise(ShowSettingsRequested);

    _toggleItem = new Forms.ToolStripMenuItem("Show overlay");
    _toggleItem.Click += (_, _) => Raise(ToggleOverlayRequested);

    var exitItem = new Forms.ToolStripMenuItem("Exit");
    exitItem.Click += (_, _) => Raise(ExitRequested);

    menu.Items.Add(settingsItem);
    menu.Items.Add(_toggleItem);
    menu.Items.Add(new Forms.ToolStripSeparator());
    menu.Items.Add(exitItem);

    menu.Opening += (_, _) =>
    {
      _toggleItem.Text = _overlayVisible ? "Hide overlay" : "Show overlay";
    };

    _notifyIcon = new Forms.NotifyIcon
    {
      Icon = _icon,
      Text = "System Monitor",
      Visible = true,
      ContextMenuStrip = menu
    };

    // Double-clicking the left button toggles Settings; right click shows the menu
    // automatically through the assigned ContextMenuStrip.
    _notifyIcon.MouseDoubleClick += (_, e) =>
    {
      if (e.Button == Forms.MouseButtons.Left)
      {
        Raise(ToggleSettingsRequested);
      }
    };
  }

  public event Action? ShowSettingsRequested;

  public event Action? ToggleSettingsRequested;

  public event Action? ToggleOverlayRequested;

  public event Action? ExitRequested;

  public void SetOverlayVisible(bool visible) => _overlayVisible = visible;

  public void SetTooltip(string text)
  {
    if (_disposed)
    {
      return;
    }

    try
    {
      _notifyIcon.Text = text.Length > 63 ? text[..63] : text;
    }
    catch
    {
      // The shell can briefly reject tooltip updates while Explorer restarts.
    }
  }

  public void ShowMinimizeBalloon()
  {
    if (_disposed || _firstMinimizeNoticeShown)
    {
      return;
    }

    _firstMinimizeNoticeShown = true;

    try
    {
      _notifyIcon.ShowBalloonTip(
          4000,
          "System Monitor",
          "Still running in the notification area. Double-click the tray icon to show or hide settings, or right-click for the menu.",
          Forms.ToolTipIcon.Info);
    }
    catch
    {
      // Balloons are best-effort.
    }
  }

  private void Raise(Action? action)
  {
    if (action is null)
    {
      return;
    }

    if (_dispatcher.CheckAccess())
    {
      action();
    }
    else
    {
      _dispatcher.BeginInvoke(action);
    }
  }

  public void Dispose()
  {
    if (_disposed)
    {
      return;
    }

    _disposed = true;

    try
    {
      _notifyIcon.Visible = false;
      _notifyIcon.ContextMenuStrip = null;
      _notifyIcon.Dispose();
    }
    catch
    {
      // Ignore.
    }

    // NotifyIcon.Dispose does not dispose the menu or fonts; releasing
    // them here avoids leaking GDI/handle resources per tray lifetime.
    try
    {
      _menu.Dispose();
      _settingsFont.Dispose();
      _menuFont.Dispose();
    }
    catch
    {
      // Ignore.
    }

    IconFactory.Destroy(_icon, _iconHandle);
  }

  private sealed class DarkColorTable : Forms.ProfessionalColorTable
  {
    private static readonly Color Background = Color.FromArgb(26, 26, 26);
    private static readonly Color Hover = Color.FromArgb(51, 51, 51);
    private static readonly Color Pressed = Color.FromArgb(31, 31, 31);
    private static readonly Color Border = Color.FromArgb(58, 58, 58);

    public override Color ToolStripDropDownBackground => Background;
    public override Color MenuItemSelected => Hover;
    public override Color MenuItemSelectedGradientBegin => Hover;
    public override Color MenuItemSelectedGradientEnd => Hover;
    public override Color MenuItemPressedGradientBegin => Pressed;
    public override Color MenuItemPressedGradientMiddle => Pressed;
    public override Color MenuItemPressedGradientEnd => Pressed;
    public override Color MenuItemBorder => Hover;
    public override Color MenuBorder => Border;
    public override Color ImageMarginGradientBegin => Background;
    public override Color ImageMarginGradientMiddle => Background;
    public override Color ImageMarginGradientEnd => Background;
    public override Color SeparatorDark => Border;
    public override Color SeparatorLight => Border;
    public override Color ToolStripBorder => Border;
    public override Color ToolStripGradientBegin => Background;
    public override Color ToolStripGradientMiddle => Background;
    public override Color ToolStripGradientEnd => Background;
  }
}
