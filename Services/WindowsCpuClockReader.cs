using System.Runtime.InteropServices;
using SystemMonitor.Interop;

namespace SystemMonitor.Services;

/// <summary>
/// Driver-free CPU clock fallback via Windows power information.
/// </summary>
internal static class WindowsCpuClockReader
{
  internal static double? TryReadMhz()
  {
    var count = Environment.ProcessorCount;
    if (count <= 0)
    {
      return null;
    }

    var buffer = IntPtr.Zero;

    try
    {
      var entrySize = Marshal.SizeOf<NativeMethods.PROCESSOR_POWER_INFORMATION>();
      var byteCount = entrySize * count;
      buffer = Marshal.AllocHGlobal(byteCount);

      var status = NativeMethods.CallNtPowerInformation(
          NativeMethods.ProcessorInformation,
          IntPtr.Zero,
          0,
          buffer,
          (uint)byteCount);
      if (status != 0)
      {
        return null;
      }

      var processors = new List<NativeMethods.PROCESSOR_POWER_INFORMATION>(count);
      for (var i = 0; i < count; i++)
      {
        var offset = IntPtr.Add(buffer, i * entrySize);
        processors.Add(Marshal.PtrToStructure<NativeMethods.PROCESSOR_POWER_INFORMATION>(offset));
      }

      return SelectEffectiveMhz(processors);
    }
    catch (Exception)
    {
      return null;
    }
    finally
    {
      if (buffer != IntPtr.Zero)
      {
        Marshal.FreeHGlobal(buffer);
      }
    }
  }

  internal static double? SelectEffectiveMhz(IReadOnlyList<NativeMethods.PROCESSOR_POWER_INFORMATION> processors)
  {
    double? highest = null;

    foreach (var processor in processors)
    {
      var mhz = processor.CurrentMhz;
      if (mhz > 200 && mhz < 7000 && (highest is null || mhz > highest.Value))
      {
        highest = mhz;
      }
    }

    return highest;
  }
}
