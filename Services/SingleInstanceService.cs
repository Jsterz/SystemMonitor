namespace SystemMonitor.Services;

/// <summary>
/// Guarantees that only one SystemMonitor process runs per Windows session,
/// no matter which copy of the executable was launched. The kernel object
/// names are fixed constants rather than being derived from the executable
/// path or name, so launching a renamed copy from another folder still
/// counts as the same app, while a second session (fast user switching)
/// gets its own instance.
/// </summary>
/// <remarks>
/// A second launch signals the running instance through a named event and
/// then exits without creating any window; the running instance shows its
/// settings window in response. Acquisition is careful about the races:
/// the running instance may still be starting (its event does not exist
/// yet), may already be shutting down (it would ignore the signal, so the
/// second launch takes over instead of vanishing), or may have crashed
/// (abandoned mutex). The elevated-restart path (<c>--replace</c>) waits
/// for the old instance to release the mutex and then takes over, so the
/// guard stays held by exactly one process at all times. Instances must be
/// created and disposed on the thread that performs acquisition (the WPF
/// UI thread), because a mutex may only be released by its owning thread.
/// </remarks>
public sealed class SingleInstanceService : IDisposable
{
  private const string MutexName = @"Local\SystemMonitor.SingleInstance";
  private const string ActivationEventName = @"Local\SystemMonitor.ShowSettings";

  // How long an elevated-restart launch waits for the previous instance to
  // shut down and release the mutex before giving up and exiting instead.
  private static readonly TimeSpan ReplaceWaitTimeout = TimeSpan.FromSeconds(10);

  // How long a second launch retries signalling while the running instance
  // is still starting up (mutex taken, activation event not created yet).
  private static readonly TimeSpan ActivationTimeout = TimeSpan.FromSeconds(3);

  // After signalling, briefly watch whether the running instance exits
  // anyway (it ignored the signal because it was already shutting down).
  private static readonly TimeSpan TakeoverGracePeriod = TimeSpan.FromMilliseconds(750);

  private readonly Action _onActivated;
  private Mutex? _mutex;
  private EventWaitHandle? _activationEvent;
  private Thread? _listenerThread;
  private bool _ownsMutex;
  private volatile bool _disposed;

  public SingleInstanceService(Action onActivated)
  {
    _onActivated = onActivated;
  }

  public bool IsPrimary => _ownsMutex && !_disposed;

  /// <summary>
  /// Tries to become the single running instance.
  /// </summary>
  /// <param name="replace">
  /// Elevated restart: wait for the previous instance to release the mutex
  /// and take over from it, instead of signalling it and exiting.
  /// </param>
  /// <param name="notifyExisting">
  /// When false (a <c>--minimized</c> launch such as logon startup), a
  /// running instance is left alone instead of being asked to show its
  /// settings window.
  /// </param>
  /// <returns>
  /// True when this process is now the one running instance. False when
  /// another instance is running and this process should exit.
  /// </returns>
  public bool TryAcquirePrimary(bool replace, bool notifyExisting)
  {
    Mutex mutex;
    bool createdNew;

    try
    {
      mutex = new Mutex(initiallyOwned: true, MutexName, out createdNew);
    }
    catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
    {
      // An instance is already running, but its mutex is not accessible
      // from this process (for example a different integrity level). The
      // app must still never start a second copy; ask the running instance
      // to show its window if the event is reachable, then exit.
      if (notifyExisting)
      {
        SignalExistingInstance();
      }

      return false;
    }

    _mutex = mutex;

    if (createdNew)
    {
      return BecomePrimary();
    }

    if (replace)
    {
      if (TryAcquireMutexOwnership(mutex, ReplaceWaitTimeout))
      {
        return BecomePrimary();
      }

      // The previous instance did not shut down in time. Never run
      // alongside it: ask it to show its window and exit instead.
      SignalExistingInstance();
      return false;
    }

    // A normal second launch: wake the running instance. It may still be
    // starting or already exiting, so retry briefly and take over if it
    // disappears instead of giving up without opening anything.
    var deadline = DateTime.UtcNow + ActivationTimeout;

    while (DateTime.UtcNow < deadline)
    {
      if (TryAcquireMutexOwnership(mutex, TimeSpan.Zero))
      {
        return BecomePrimary();
      }

      if (notifyExisting && TrySignalExistingInstance())
      {
        var graceDeadline = DateTime.UtcNow + TakeoverGracePeriod;

        while (DateTime.UtcNow < graceDeadline)
        {
          if (TryAcquireMutexOwnership(mutex, TimeSpan.Zero))
          {
            return BecomePrimary();
          }

          Thread.Sleep(50);
        }

        return false;
      }

      Thread.Sleep(100);
    }

    if (TryAcquireMutexOwnership(mutex, TimeSpan.Zero))
    {
      return BecomePrimary();
    }

    if (notifyExisting)
    {
      SignalExistingInstance();
    }

    return false;
  }

  public void Dispose()
  {
    if (_disposed)
    {
      return;
    }

    _disposed = true;

    // Stop listening before releasing the mutex: a replacement instance
    // takes over the moment the mutex is released and must be the only
    // listener on the activation event from then on.
    try
    {
      _activationEvent?.Set();
    }
    catch
    {
      // The listener may already be gone.
    }

    try
    {
      _listenerThread?.Join(TimeSpan.FromSeconds(1));
    }
    catch
    {
      // Ignore.
    }

    try
    {
      _activationEvent?.Dispose();
    }
    catch
    {
      // Ignore.
    }

    _activationEvent = null;
    _listenerThread = null;

    if (_mutex is not null)
    {
      // Only the owning process releases the mutex. A second instance
      // holds a handle to it without owning it, and releasing would throw.
      if (_ownsMutex)
      {
        try
        {
          _mutex.ReleaseMutex();
        }
        catch
        {
          // Ignore.
        }
      }

      try
      {
        _mutex.Dispose();
      }
      catch
      {
        // Ignore.
      }

      _mutex = null;
      _ownsMutex = false;
    }
  }

  private bool BecomePrimary()
  {
    _ownsMutex = true;
    StartListener();
    return true;
  }

  private void StartListener()
  {
    try
    {
      _activationEvent = new EventWaitHandle(
          initialState: false,
          EventResetMode.AutoReset,
          ActivationEventName);

      _listenerThread = new Thread(Listen)
      {
        IsBackground = true,
        Name = "SystemMonitor activation listener"
      };
      _listenerThread.Start();
    }
    catch
    {
      // The mutex alone still enforces a single instance; without the
      // listener a second launch simply exits instead of opening this one.
    }
  }

  private void Listen()
  {
    while (!_disposed)
    {
      bool signaled;

      try
      {
        signaled = _activationEvent!.WaitOne();
      }
      catch
      {
        // The event was disposed during shutdown.
        break;
      }

      if (!signaled || _disposed)
      {
        break;
      }

      try
      {
        _onActivated();
      }
      catch
      {
        // Activation is best-effort; keep listening for the next launch.
      }
    }
  }

  private static bool TryAcquireMutexOwnership(Mutex mutex, TimeSpan timeout)
  {
    try
    {
      return mutex.WaitOne(timeout);
    }
    catch (AbandonedMutexException)
    {
      // The previous owner died without releasing the mutex, but WaitOne
      // still granted ownership to this process.
      return true;
    }
    catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
    {
      return false;
    }
  }

  private static bool TrySignalExistingInstance()
  {
    try
    {
      using var activationEvent = EventWaitHandle.OpenExisting(ActivationEventName);
      activationEvent.Set();
      return true;
    }
    catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException
                                      or UnauthorizedAccessException
                                      or IOException)
    {
      // The running instance is still starting (event not created yet),
      // already gone, or not reachable from this process.
      return false;
    }
  }

  private static void SignalExistingInstance()
  {
    for (var attempt = 0; attempt < 10; attempt++)
    {
      if (TrySignalExistingInstance())
      {
        return;
      }

      Thread.Sleep(100);
    }
  }
}
