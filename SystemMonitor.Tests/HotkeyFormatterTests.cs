using SystemMonitor.Services;
using Xunit;

namespace SystemMonitor.Tests;

public sealed class HotkeyFormatterTests
{
  [Fact]
  public void Format_ListsModifiersInFixedOrderBeforeTheKey()
  {
    // Ctrl + Alt + Shift + Win.
    Assert.Equal("Ctrl + Alt + Shift + Win + A", HotkeyFormatter.Format(0x000F, 0x41));
    Assert.Equal("Ctrl + Shift + 1", HotkeyFormatter.Format(0x0006, 0x31));
    Assert.Equal("A", HotkeyFormatter.Format(0, 0x41));
  }

  [Fact]
  public void Format_IgnoresBitsOutsideTheModifierMask()
  {
    // MOD_NOREPEAT and any junk bits must not leak into the label.
    Assert.Equal("Ctrl + A", HotkeyFormatter.Format(0x4002, 0x41));
  }

  [Fact]
  public void KeyName_MapsRepresentativeKeys()
  {
    Assert.Equal("1", HotkeyFormatter.KeyName(0x31));
    Assert.Equal("Num 5", HotkeyFormatter.KeyName(0x65));
    Assert.Equal("Enter", HotkeyFormatter.KeyName(0x0D));
    Assert.Equal("Space", HotkeyFormatter.KeyName(0x20));
    Assert.Equal("Esc", HotkeyFormatter.KeyName(0x1B));
    Assert.Equal("F5", HotkeyFormatter.KeyName(0x74));
  }
}
