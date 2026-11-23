using MechCtrl.Hardware;

namespace MechCtrl.Tests;

public class RegisterConstantsTests
{
    [Theory]
    [InlineData(nameof(EcRegisters.ApOemByte), 0x0741)]
    [InlineData(nameof(EcRegisters.FanBoostClamp), 0x0751)]
    [InlineData(nameof(EcRegisters.TriggerByte), 0x0767)]
    [InlineData(nameof(EcRegisters.StatusByte), 0x0768)]
    [InlineData(nameof(EcRegisters.ModeIndex), 0x07AB)]
    [InlineData(nameof(EcRegisters.BacklightWhite), 0x078C)]
    [InlineData(nameof(EcRegisters.CustomPl1), 0x0783)]
    [InlineData(nameof(EcRegisters.CustomPl2), 0x0784)]
    [InlineData(nameof(EcRegisters.CustomPl4), 0x0785)]
    [InlineData(nameof(EcRegisters.CustomTcc), 0x0786)]
    public void Address_matches_documented_value(string name, int expected)
    {
        var actual = name switch
        {
            nameof(EcRegisters.ApOemByte) => EcRegisters.ApOemByte,
            nameof(EcRegisters.FanBoostClamp) => EcRegisters.FanBoostClamp,
            nameof(EcRegisters.TriggerByte) => EcRegisters.TriggerByte,
            nameof(EcRegisters.StatusByte) => EcRegisters.StatusByte,
            nameof(EcRegisters.ModeIndex) => EcRegisters.ModeIndex,
            nameof(EcRegisters.BacklightWhite) => EcRegisters.BacklightWhite,
            nameof(EcRegisters.CustomPl1) => EcRegisters.CustomPl1,
            nameof(EcRegisters.CustomPl2) => EcRegisters.CustomPl2,
            nameof(EcRegisters.CustomPl4) => EcRegisters.CustomPl4,
            nameof(EcRegisters.CustomTcc) => EcRegisters.CustomTcc,
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

        Assert.Equal((ushort)expected, actual);
    }

    [Fact]
    public void Fan_boost_and_super_perf_bits_match_documentation()
    {
        Assert.Equal(0x40, EcMasks.FanBoostClampBit);
        Assert.Equal(0x10, EcMasks.SuperPerfBit);
    }

    [Fact]
    public void Keyboard_backlight_latch_bit_is_0x20()
    {
        Assert.Equal(0x20, EcMasks.TriggerRgbKb);
    }
}