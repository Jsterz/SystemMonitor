using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SystemMonitor.Interop;
using DrawingIcon = System.Drawing.Icon;
using Forms = System.Windows.Forms;

namespace SystemMonitor.Services;

public static class IconFactory
{
  private const string IconResource = "pack://application:,,,/SystemMonitor;component/Assets/app.ico";

  /// <summary>
  /// Loads the icon frame that best matches the notification-area size so the
  /// tray icon stays crisp at any display scaling.
  /// </summary>
  public static (DrawingIcon Icon, IntPtr Handle) CreateTrayIcon()
  {
    using var stream = OpenIconStream();
    using var sized = new DrawingIcon(stream, Forms.SystemInformation.SmallIconSize);
    var handle = NativeMethods.CopyIcon(sized.Handle);
    return (DrawingIcon.FromHandle(handle), handle);
  }

  /// <summary>Window icon used by the settings window and Alt+Tab.</summary>
  public static ImageSource CreateAppIcon()
  {
    using var stream = OpenIconStream();
    var decoder = new IconBitmapDecoder(
        stream,
        BitmapCreateOptions.PreservePixelFormat,
        BitmapCacheOption.OnLoad);

    var frame = decoder.Frames.FirstOrDefault(f => f.PixelWidth == 32)
        ?? decoder.Frames.OrderByDescending(f => f.PixelWidth).First();

    frame.Freeze();
    return frame;
  }

  public static void Destroy(DrawingIcon icon, IntPtr handle)
  {
    try
    {
      icon.Dispose();
    }
    catch
    {
      // Ignore.
    }

    if (handle != IntPtr.Zero)
    {
      NativeMethods.DestroyIcon(handle);
    }
  }

  private static Stream OpenIconStream()
  {
    var resource = Application.GetResourceStream(new Uri(IconResource, UriKind.Absolute));
    return resource?.Stream
        ?? throw new InvalidOperationException("The application icon could not be loaded.");
  }
}
