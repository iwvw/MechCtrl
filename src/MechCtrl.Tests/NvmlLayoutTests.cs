using System.Runtime.InteropServices;
using MechCtrl.Hardware;

namespace MechCtrl.Tests;

public class NvmlLayoutTests
{
    [Fact]
    public void NvmlMemoryV2_matches_native_layout()
    {
        Assert.Equal(40, Marshal.SizeOf<Nvml.NvmlMemoryV2>());
        Assert.Equal(0, Marshal.OffsetOf<Nvml.NvmlMemoryV2>(nameof(Nvml.NvmlMemoryV2.Version)).ToInt32());
        Assert.Equal(8, Marshal.OffsetOf<Nvml.NvmlMemoryV2>(nameof(Nvml.NvmlMemoryV2.Total)).ToInt32());
    }

    [Fact]
    public void MemoryV2Version_uses_struct_version_macro()
    {
        Assert.Equal(40u | (2u << 24), Nvml.MemoryV2Version);
    }
}