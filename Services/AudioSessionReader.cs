using System.Runtime.InteropServices;

namespace SystemMonitor.Services;

/// <summary>
/// Reads which processes own an active audio session on any active render endpoint.
/// All methods are best-effort and never throw.
/// </summary>
public static class AudioSessionReader
{
  private const int ERender = 0;
  private const int DeviceStateActive = 1;
  private const int AudioSessionStateActive = 1;
  private const int ClsCtxAll = 23;

  /// <summary>
  /// Returns the process ids that own at least one audio session in the Active state
  /// on any active render endpoint. Never throws; returns an empty set on failure.
  /// </summary>
  public static IReadOnlySet<int> GetProcessesWithActiveAudio()
  {
    var activePids = new HashSet<int>();
    IMMDeviceEnumerator? enumerator = null;
    IMMDeviceCollection? collection = null;
    try
    {
      enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
      if (enumerator.EnumAudioEndpoints(ERender, DeviceStateActive, out collection) != 0 || collection is null)
      {
        return activePids;
      }

      if (collection.GetCount(out var deviceCount) != 0)
      {
        return activePids;
      }

      for (var deviceIndex = 0; deviceIndex < deviceCount; deviceIndex++)
      {
        IMMDevice? device = null;
        object? managerObject = null;
        IAudioSessionManager2? manager = null;
        IAudioSessionEnumerator? sessionEnumerator = null;
        try
        {
          if (collection.Item(deviceIndex, out device) != 0 || device is null)
          {
            continue;
          }

          var managerIid = typeof(IAudioSessionManager2).GUID;
          if (device.Activate(ref managerIid, ClsCtxAll, IntPtr.Zero, out managerObject) != 0 || managerObject is null)
          {
            continue;
          }

          manager = managerObject as IAudioSessionManager2;
          if (manager is null)
          {
            continue;
          }

          if (manager.GetSessionEnumerator(out sessionEnumerator) != 0 || sessionEnumerator is null)
          {
            continue;
          }

          if (sessionEnumerator.GetCount(out var sessionCount) != 0)
          {
            continue;
          }

          for (var sessionIndex = 0; sessionIndex < sessionCount; sessionIndex++)
          {
            IAudioSessionControl? control = null;
            IAudioSessionControl2? control2 = null;
            try
            {
              if (sessionEnumerator.GetSession(sessionIndex, out control) != 0 || control is null)
              {
                continue;
              }

              control2 = control as IAudioSessionControl2;
              if (control2 is null)
              {
                continue;
              }

              if (control2.GetState(out var state) != 0 || state != AudioSessionStateActive)
              {
                continue;
              }

              if (control2.GetProcessId(out var processId) != 0)
              {
                continue;
              }

              if (processId > 4)
              {
                activePids.Add(processId);
              }
            }
            catch
            {
              // Skip sessions that cannot be inspected.
            }
            finally
            {
              if (control2 is not null && !ReferenceEquals(control2, control))
              {
                ReleaseComObject(control2);
              }

              ReleaseComObject(control);
            }
          }
        }
        catch
        {
          // Skip endpoints that cannot be inspected.
        }
        finally
        {
          ReleaseComObject(sessionEnumerator);
          if (manager is not null && !ReferenceEquals(manager, managerObject))
          {
            ReleaseComObject(manager);
          }

          ReleaseComObject(managerObject);
          ReleaseComObject(device);
        }
      }
    }
    catch
    {
      // Return whatever was collected so far.
    }
    finally
    {
      ReleaseComObject(collection);
      ReleaseComObject(enumerator);
    }

    return activePids;
  }

  private static void ReleaseComObject(object? value)
  {
    if (value is null)
    {
      return;
    }

    try
    {
      if (Marshal.IsComObject(value))
      {
        Marshal.ReleaseComObject(value);
      }
    }
    catch
    {
      // Ignore release failures.
    }
  }

  [ComImport]
  [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
  private class MMDeviceEnumeratorComObject
  {
  }

  [ComImport]
  [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IMMDeviceEnumerator
  {
    [PreserveSig]
    int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection? devices);

    [PreserveSig]
    int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? endpoint);

    [PreserveSig]
    int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice? device);

    [PreserveSig]
    int RegisterEndpointNotificationCallback(IntPtr client);

    [PreserveSig]
    int UnregisterEndpointNotificationCallback(IntPtr client);
  }

  [ComImport]
  [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IMMDeviceCollection
  {
    [PreserveSig]
    int GetCount(out int count);

    [PreserveSig]
    int Item(int index, out IMMDevice? device);
  }

  [ComImport]
  [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IMMDevice
  {
    [PreserveSig]
    int Activate(
      ref Guid iid,
      int clsCtx,
      IntPtr activationParams,
      [MarshalAs(UnmanagedType.IUnknown)] out object? iUnknown);

    [PreserveSig]
    int OpenPropertyStore(int access, out IntPtr propertyStore);

    [PreserveSig]
    int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);

    [PreserveSig]
    int GetState(out int state);
  }

  [ComImport]
  [Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IAudioSessionManager2
  {
    [PreserveSig]
    int GetAudioSessionControl(IntPtr audioSessionGuid, int streamFlags, out IAudioSessionControl? sessionControl);

    [PreserveSig]
    int GetSimpleAudioVolume(IntPtr audioSessionGuid, int streamFlags, out IntPtr simpleAudioVolume);

    [PreserveSig]
    int GetSessionEnumerator(out IAudioSessionEnumerator? sessionEnumerator);

    [PreserveSig]
    int RegisterSessionNotification(IntPtr sessionNotification);

    [PreserveSig]
    int UnregisterSessionNotification(IntPtr sessionNotification);

    [PreserveSig]
    int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId, IntPtr duckNotification);

    [PreserveSig]
    int UnregisterDuckNotification(IntPtr duckNotification);
  }

  [ComImport]
  [Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IAudioSessionEnumerator
  {
    [PreserveSig]
    int GetCount(out int sessionCount);

    [PreserveSig]
    int GetSession(int sessionIndex, out IAudioSessionControl? session);
  }

  [ComImport]
  [Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IAudioSessionControl
  {
    [PreserveSig]
    int GetState(out int state);

    [PreserveSig]
    int GetDisplayName(out IntPtr displayName);

    [PreserveSig]
    int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string displayName, ref Guid eventContext);

    [PreserveSig]
    int GetIconPath(out IntPtr iconPath);

    [PreserveSig]
    int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string iconPath, ref Guid eventContext);

    [PreserveSig]
    int GetGroupingParam(out Guid groupingParam);

    [PreserveSig]
    int SetGroupingParam(ref Guid groupingParam, ref Guid eventContext);

    [PreserveSig]
    int RegisterAudioSessionNotification(IntPtr newNotifications);

    [PreserveSig]
    int UnregisterAudioSessionNotification(IntPtr newNotifications);
  }

  [ComImport]
  [Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IAudioSessionControl2
  {
    [PreserveSig]
    int GetState(out int state);

    [PreserveSig]
    int GetDisplayName(out IntPtr displayName);

    [PreserveSig]
    int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string displayName, ref Guid eventContext);

    [PreserveSig]
    int GetIconPath(out IntPtr iconPath);

    [PreserveSig]
    int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string iconPath, ref Guid eventContext);

    [PreserveSig]
    int GetGroupingParam(out Guid groupingParam);

    [PreserveSig]
    int SetGroupingParam(ref Guid groupingParam, ref Guid eventContext);

    [PreserveSig]
    int RegisterAudioSessionNotification(IntPtr newNotifications);

    [PreserveSig]
    int UnregisterAudioSessionNotification(IntPtr newNotifications);

    [PreserveSig]
    int GetSessionIdentifier(out IntPtr sessionIdentifier);

    [PreserveSig]
    int GetSessionInstanceIdentifier(out IntPtr sessionInstanceIdentifier);

    [PreserveSig]
    int GetProcessId(out int processId);

    [PreserveSig]
    int IsSystemSoundsSession();

    [PreserveSig]
    int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
  }
}
