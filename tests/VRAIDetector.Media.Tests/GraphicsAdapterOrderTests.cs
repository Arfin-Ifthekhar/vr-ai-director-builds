using VRAIDetector.Media;
using Xunit;

namespace VRAIDetector.Media.Tests;

/// <summary>The diagnostic build retains the public 0.4.7 adapter-zero behavior.</summary>
public sealed class GraphicsAdapterOrderTests
{
    private const ulong GB = 1UL << 30;

    [Fact]
    public void Laptop_still_uses_card_zero_when_nvidia_has_more_memory()
    {
        var selected = GraphicsAdapters.Default([
            new(0, "Intel(R) UHD Graphics", 0x8086, 128UL << 20, false),
            new(1, "NVIDIA GeForce RTX 3060 Laptop GPU", 0x10DE, 6 * GB, false),
            new(2, "Microsoft Basic Render Driver", 0x1414, 0, true)]);

        Assert.Equal(0u, selected.Index);
        Assert.Equal("Intel(R) UHD Graphics", selected.Name);
    }

    [Fact]
    public void Without_a_list_the_default_card_is_zero()
    {
        Assert.Equal(0u, GraphicsAdapters.Default([]).Index);
    }

    [Fact]
    public void Card_description_names_the_memory_for_the_log()
    {
        Assert.Equal("NVIDIA GeForce RTX 3060 Laptop GPU (6 GB, card 1)", new GraphicsAdapter(1, "NVIDIA GeForce RTX 3060 Laptop GPU", 0x10DE, 6 * GB, false).ToString());
        Assert.Equal("Intel(R) UHD Graphics (card 0)", new GraphicsAdapter(0, "Intel(R) UHD Graphics", 0x8086, 128UL << 20, false).ToString());
    }
}
