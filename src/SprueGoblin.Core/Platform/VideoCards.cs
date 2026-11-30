using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace SprueGoblin.Core.Platform;

public enum GpuVendor
{
    Nvidia,
    Amd,
    Intel,
    Apple,
    Other,
}

/// <param name="MemoryBytes">Video memory; for Apple Silicon the memory the graphics may use of the shared memory.</param>
public sealed record VideoCard(string Name, long MemoryBytes, GpuVendor Vendor)
{
    /// <summary>Rounded down, as cards are sold: an 11,264 MiB card is an 11 GB card.</summary>
    public int MemoryGigabytes => (int)(MemoryBytes >> 30);
}

/// <summary>
/// Finds the graphics cards and their memory, which decides which model the built-in AI can run. Windows knows every
/// card's memory in the registry; Linux is asked through nvidia-smi and the AMD driver's files; Apple Silicon shares
/// its memory with the graphics.
/// </summary>
public static class VideoCards
{
    // The display adapters' class in the Windows registry.
    private const string DisplayClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    /// <summary>The cards of this computer; empty when none could be read.</summary>
    public static IReadOnlyList<VideoCard> Find()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return FromRegistry();
            }

            if (OperatingSystem.IsMacOS())
            {
                return AppleSilicon();
            }

            return [.. FromNvidiaSmi(), .. FromAmdDriver()];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or InvalidOperationException)
        {
            return [];
        }
    }

    /// <summary>The card with the most memory, which the AI should run on; null when there is none.</summary>
    public static VideoCard? Best(IReadOnlyList<VideoCard> cards)
    {
        return cards.MaxBy(card => card.MemoryBytes);
    }

    /// <summary>Reads "name, MiB" lines, as nvidia-smi writes them for --query-gpu=name,memory.total.</summary>
    public static IReadOnlyList<VideoCard> ParseNvidiaSmi(string output)
    {
        List<VideoCard> cards = [];
        foreach (string line in output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            int comma = line.LastIndexOf(',');
            if (comma > 0 && long.TryParse(line[(comma + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long mebibytes))
            {
                string name = line[..comma].Trim();
                cards.Add(new VideoCard(name, mebibytes << 20, VendorOf(name)));
            }
        }

        return cards;
    }

    public static GpuVendor VendorOf(string name)
    {
        if (name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || name.Contains("GeForce", StringComparison.OrdinalIgnoreCase))
        {
            return GpuVendor.Nvidia;
        }

        if (name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || name.Contains("Radeon", StringComparison.OrdinalIgnoreCase))
        {
            return GpuVendor.Amd;
        }

        if (name.Contains("Intel", StringComparison.OrdinalIgnoreCase))
        {
            return GpuVendor.Intel;
        }

        return name.Contains("Apple", StringComparison.OrdinalIgnoreCase) ? GpuVendor.Apple : GpuVendor.Other;
    }

    /// <summary>
    /// Each adapter's subkey holds its name and, as a 64-bit number, its memory: the older 32-bit value stops at
    /// 4 GB.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static List<VideoCard> FromRegistry()
    {
        List<VideoCard> cards = [];
        using RegistryKey? adapters = Registry.LocalMachine.OpenSubKey(DisplayClassKey);
        foreach (string subkeyName in adapters?.GetSubKeyNames() ?? [])
        {
            if (ReadAdapter(adapters!, subkeyName) is { } card)
            {
                cards.Add(card);
            }
        }

        return cards;
    }

    /// <summary>One adapter; null for the keys beside them, such as "Configuration", which only the system may open.</summary>
    [SupportedOSPlatform("windows")]
    private static VideoCard? ReadAdapter(RegistryKey adapters, string subkeyName)
    {
        try
        {
            using RegistryKey? adapter = adapters.OpenSubKey(subkeyName);
            return adapter?.GetValue("DriverDesc") is string name && MemoryOf(adapter) is long memory and > 0
                ? new VideoCard(name, memory, VendorOf(name))
                : null;
        }
        catch (System.Security.SecurityException)
        {
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static long? MemoryOf(RegistryKey adapter)
    {
        return adapter.GetValue("HardwareInformation.qwMemorySize") switch
        {
            long memory => memory,
            byte[] { Length: >= 8 } bytes => BitConverter.ToInt64(bytes, 0),
            _ => adapter.GetValue("HardwareInformation.MemorySize") switch
            {
                int memory => (uint)memory,
                byte[] { Length: >= 4 } bytes => BitConverter.ToUInt32(bytes, 0),
                _ => null,
            },
        };
    }

    private static IReadOnlyList<VideoCard> FromNvidiaSmi()
    {
        try
        {
            var start = new ProcessStartInfo("nvidia-smi") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add("--query-gpu=name,memory.total");
            start.ArgumentList.Add("--format=csv,noheader,nounits");
            using var process = Process.Start(start);
            if (process is null)
            {
                return [];
            }

            string output = process.StandardOutput.ReadToEnd();
            return process.WaitForExit(5000) ? ParseNvidiaSmi(output) : [];
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // No NVIDIA driver, so no nvidia-smi.
            return [];
        }
    }

    /// <summary>The amdgpu driver tells each card's memory in bytes under /sys/class/drm.</summary>
    private static List<VideoCard> FromAmdDriver()
    {
        List<VideoCard> cards = [];
        if (!Directory.Exists("/sys/class/drm"))
        {
            return cards;
        }

        foreach (string card in Directory.EnumerateDirectories("/sys/class/drm", "card?"))
        {
            string memoryFile = Path.Combine(card, "device", "mem_info_vram_total");
            if (File.Exists(memoryFile) && long.TryParse(File.ReadAllText(memoryFile).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long memory))
            {
                cards.Add(new VideoCard("AMD Radeon", memory, GpuVendor.Amd));
            }
        }

        return cards;
    }

    /// <summary>
    /// Apple Silicon has no memory of its own for the graphics; macOS lets it use about two thirds of the shared
    /// memory. Intel Macs are left out: their graphics are too small for a model.
    /// </summary>
    private static IReadOnlyList<VideoCard> AppleSilicon()
    {
        if (RuntimeInformation.OSArchitecture != Architecture.Arm64)
        {
            return [];
        }

        long total = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        return [new VideoCard("Apple Silicon", total / 3 * 2, GpuVendor.Apple)];
    }
}
