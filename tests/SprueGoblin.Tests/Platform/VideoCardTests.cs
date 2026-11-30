using SprueGoblin.Core.Platform;

namespace SprueGoblin.Tests.Platform;

public sealed class VideoCardTests
{
    [Fact]
    public void NvidiaSmi_IsRead()
    {
        const string Output = "NVIDIA GeForce RTX 2080 Ti, 11264\nNVIDIA GeForce GT 1030, 2048\n";

        IReadOnlyList<VideoCard> cards = VideoCards.ParseNvidiaSmi(Output);

        Assert.Equal(
            [new VideoCard("NVIDIA GeForce RTX 2080 Ti", 11264L << 20, GpuVendor.Nvidia), new VideoCard("NVIDIA GeForce GT 1030", 2048L << 20, GpuVendor.Nvidia)],
            cards);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("NVIDIA-SMI has failed because it couldn't communicate with the NVIDIA driver.", 0)]
    public void NvidiaSmi_WithoutACard_FindsNone(string output, int expected)
    {
        Assert.Equal(expected, VideoCards.ParseNvidiaSmi(output).Count);
    }

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4070", GpuVendor.Nvidia)]
    [InlineData("AMD Radeon RX 7900 XTX", GpuVendor.Amd)]
    [InlineData("Radeon RX 6800", GpuVendor.Amd)]
    [InlineData("Intel(R) Arc(TM) A770 Graphics", GpuVendor.Intel)]
    [InlineData("Microsoft Basic Display Adapter", GpuVendor.Other)]
    public void Vendor_ComesFromTheName(string name, GpuVendor expected)
    {
        Assert.Equal(expected, VideoCards.VendorOf(name));
    }

    [Fact]
    public void TheBest_IsTheOneWithTheMostMemory()
    {
        VideoCard[] cards = [new("Intel UHD", 1L << 30, GpuVendor.Intel), new("NVIDIA GeForce RTX 2080 Ti", 11L << 30, GpuVendor.Nvidia)];

        Assert.Equal("NVIDIA GeForce RTX 2080 Ti", VideoCards.Best(cards)?.Name);
        Assert.Null(VideoCards.Best([]));
    }

    [Fact]
    public void Memory_IsShownInGigabytes()
    {
        Assert.Equal(11, new VideoCard("x", 11264L << 20, GpuVendor.Nvidia).MemoryGigabytes);
    }

    [Fact(Explicit = true)]
    public void ThisComputer_PrintsItsCards()
    {
        foreach (VideoCard card in VideoCards.Find())
        {
            TestContext.Current.TestOutputHelper?.WriteLine($"{card.Name}: {card.MemoryGigabytes} GB, {card.Vendor}");
        }
    }
}
