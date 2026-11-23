using System.Text.Json;
using MechCtrl.Hardware;

namespace MechCtrl.Tests;

public class PowerPresetTests
{
    [Fact]
    public void Builtin_presets_pass_validation()
    {
        foreach (var preset in PowerPresets.Builtin)
        {
            preset.Validate();
        }
    }

    [Fact]
    public void Builtin_preset_keys_are_unique_and_not_empty()
    {
        var keys = PowerPresets.Builtin.Select(p => p.Key).ToArray();

        Assert.All(keys, k => Assert.False(string.IsNullOrWhiteSpace(k)));
        Assert.Equal(keys.Length, keys.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Serialized_preset_omits_computed_summaries()
    {
        var json = JsonSerializer.Serialize(PowerPresets.Builtin[0]);

        Assert.DoesNotContain(nameof(PowerPreset.Summary), json);
        Assert.DoesNotContain(nameof(PowerPreset.GlobalSummary), json);
    }

    [Fact]
    public void Validate_rejects_pl4_below_pl2_plus_20()
    {
        var bad = PowerPresets.Builtin[0] with { Pl1 = 15, Pl2 = 100, Pl4 = 110 };

        Assert.Throws<InvalidOperationException>(() => bad.Validate());
    }
}