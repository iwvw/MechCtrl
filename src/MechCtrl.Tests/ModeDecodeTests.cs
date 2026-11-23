using MechCtrl.Hardware;

namespace MechCtrl.Tests;

public class ModeDecodeTests
{
    [Theory]
    [InlineData(0x00, 0xA0, 0x40, PowerMode.Office)]
    [InlineData(0x00, 0xA0, 0x41, PowerMode.Custom)]
    [InlineData(0x00, 0x00, 0x40, PowerMode.Balance)]
    [InlineData(0x10, 0x10, 0x40, PowerMode.Turbo)]
    [InlineData(0x10, 0x10, 0x41, PowerMode.Custom)]
    [InlineData(0x00, 0xE0, 0x40, PowerMode.Office)]
    [InlineData(0x00, 0xE0, 0x41, PowerMode.Custom)]
    [InlineData(0x00, 0x20, 0x40, PowerMode.Balance)]
    public void DecodeMode_matches_documented_semantics(
        byte rawMode, byte clamp, byte customMode, PowerMode expected)
    {
        Assert.Equal(expected, PowerTelemetry.DecodeMode(rawMode, clamp, customMode));
    }

    [Fact]
    public void Office_with_fan_boost_is_not_misread_as_balance()
    {
        Assert.Equal(PowerMode.Office, PowerTelemetry.DecodeMode(0x00, 0xA0 | 0x40, 0x40));
    }
}