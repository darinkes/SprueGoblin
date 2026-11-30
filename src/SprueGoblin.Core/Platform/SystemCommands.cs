using System.ComponentModel;
using System.Diagnostics;

namespace SprueGoblin.Core.Platform;

public enum HostSystem
{
    Windows,
    MacOS,
    Linux,
}

/// <summary>What the commands need to know about the system, so they can be worked out and tested anywhere.</summary>
public interface ISystemEnvironment
{
    HostSystem System { get; }

    string ProgramFiles { get; }

    /// <summary>True for an existing file or folder (a macOS app is a folder).</summary>
    bool Exists(string path);

    bool IsOnPath(string program);

    bool IsFlatpakInstalled(string applicationId);
}

/// <summary>A program to start with its arguments, each passed as it is, without a shell in between.</summary>
public sealed record SystemCommand(string FileName, IReadOnlyList<string> Arguments)
{
    /// <summary>
    /// Passed as the whole command line instead of <see cref="Arguments"/>, for a program that parses its own:
    /// explorer.exe wants /select,"path", which no quoting of single arguments produces.
    /// </summary>
    public string? CommandLine { get; init; }

    public bool Equals(SystemCommand? other)
    {
        return other is not null && FileName == other.FileName && Arguments.SequenceEqual(other.Arguments) && CommandLine == other.CommandLine;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(FileName, Arguments.Count);
    }

    public override string ToString()
    {
        return $"{FileName} {CommandLine ?? string.Join(' ', Arguments)}";
    }

    /// <summary>How the program is started: no shell, the arguments one by one or the command line as it is.</summary>
    public ProcessStartInfo StartInfo()
    {
        var startInfo = new ProcessStartInfo(FileName) { UseShellExecute = false };
        if (CommandLine is not null)
        {
            startInfo.Arguments = CommandLine;
            return startInfo;
        }

        foreach (string argument in Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    /// <summary>Starts the program; false when it could not be started (not found, no permission).</summary>
    public bool TryStart()
    {
        try
        {
            using var process = Process.Start(StartInfo());
            return process is not null;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}

/// <summary>How to open model files in the slicer: Bambu Studio where it is usually installed, or the user's choice.</summary>
public static class SlicerCommands
{
    public const string BambuStudioFlatpak = "com.bambulab.BambuStudio";

    /// <param name="slicerPath">The slicer from the settings; null for Bambu Studio in its usual place.</param>
    /// <returns>Null when no slicer was found.</returns>
    public static SystemCommand? Open(ISystemEnvironment environment, string? slicerPath, IReadOnlyList<string> files)
    {
        if (!string.IsNullOrWhiteSpace(slicerPath))
        {
            return environment.Exists(slicerPath) ? Start(environment, slicerPath, files) : null;
        }

        return environment.System switch
        {
            HostSystem.Windows => FindOnWindows(environment, files),
            HostSystem.MacOS => FindOnMacOS(environment, files),
            _ => FindOnLinux(environment, files),
        };
    }

    /// <summary>
    /// Where Bambu Studio was found, for the settings to show: its path, the command on the PATH, or the flatpak's
    /// name. Null when it was not found.
    /// </summary>
    public static string? DefaultLocation(ISystemEnvironment environment)
    {
        if (Open(environment, slicerPath: null, []) is not { } command)
        {
            return null;
        }

        return command.FileName switch
        {
            "open" => command.Arguments[1],
            "flatpak" => $"flatpak {BambuStudioFlatpak}",
            _ => command.FileName,
        };
    }

    private static SystemCommand? FindOnWindows(ISystemEnvironment environment, IReadOnlyList<string> files)
    {
        // Joined by hand: this is always a Windows path, also when the command is worked out in a test elsewhere.
        string path = $@"{environment.ProgramFiles.TrimEnd('\\')}\Bambu Studio\bambu-studio.exe";
        return environment.Exists(path) ? new SystemCommand(path, files) : null;
    }

    private static SystemCommand? FindOnMacOS(ISystemEnvironment environment, IReadOnlyList<string> files)
    {
        const string App = "/Applications/BambuStudio.app";
        return environment.Exists(App) ? Start(environment, App, files) : null;
    }

    private static SystemCommand? FindOnLinux(ISystemEnvironment environment, IReadOnlyList<string> files)
    {
        if (environment.IsOnPath("bambu-studio"))
        {
            return new SystemCommand("bambu-studio", files);
        }

        // The flatpak sandbox only sees files outside the home folder that are forwarded between the @@ marks.
        if (environment.IsOnPath("flatpak") && environment.IsFlatpakInstalled(BambuStudioFlatpak))
        {
            return new SystemCommand("flatpak", ["run", "--file-forwarding", BambuStudioFlatpak, "@@", .. files, "@@"]);
        }

        return null;
    }

    /// <summary>A macOS app is a folder and is started through "open -a"; anything else is run directly.</summary>
    private static SystemCommand Start(ISystemEnvironment environment, string program, IReadOnlyList<string> files)
    {
        bool isMacApp = environment.System == HostSystem.MacOS && program.EndsWith(".app", StringComparison.OrdinalIgnoreCase);
        return isMacApp ? new SystemCommand("open", ["-a", program, .. files]) : new SystemCommand(program, files);
    }
}

/// <summary>How to show a file in the system's file manager, selected where the system can do that.</summary>
public static class RevealCommands
{
    public static SystemCommand Reveal(ISystemEnvironment environment, string path)
    {
        return environment.System switch
        {
            // Windows paths can't hold a quote, so quoting the path is all the escaping it needs.
            HostSystem.Windows => new SystemCommand("explorer.exe", []) { CommandLine = $"/select,\"{path}\"" },
            HostSystem.MacOS => new SystemCommand("open", ["-R", path]),
            _ => RevealOnLinux(environment, path),
        };
    }

    /// <summary>
    /// The freedesktop FileManager1 interface selects the file in Nautilus, Dolphin, Nemo and others; without
    /// D-Bus the folder is opened instead.
    /// </summary>
    private static SystemCommand RevealOnLinux(ISystemEnvironment environment, string path)
    {
        if (!environment.IsOnPath("dbus-send"))
        {
            int slash = path.LastIndexOf('/');
            return new SystemCommand("xdg-open", [slash > 0 ? path[..slash] : "/"]);
        }

        string uri = "file://" + string.Join('/', path.Split('/').Select(Uri.EscapeDataString));
        return new SystemCommand("dbus-send",
        [
            "--session", "--dest=org.freedesktop.FileManager1", "--type=method_call",
            "/org/freedesktop/FileManager1", "org.freedesktop.FileManager1.ShowItems",
            $"array:string:{uri}", "string:",
        ]);
    }
}

/// <summary>The system SprueGoblin runs on.</summary>
public sealed class SystemEnvironment : ISystemEnvironment
{
    public HostSystem System { get; } = Detect();

    public string ProgramFiles { get; } = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

    public bool Exists(string path)
    {
        return File.Exists(path) || Directory.Exists(path);
    }

    public bool IsOnPath(string program)
    {
        string[] folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        string[] extensions = System == HostSystem.Windows ? [".exe", ".cmd", ".bat"] : [""];
        return folders.Any(folder => extensions.Any(extension => File.Exists(Path.Combine(folder, program + extension))));
    }

    private static HostSystem Detect()
    {
        if (OperatingSystem.IsWindows())
        {
            return HostSystem.Windows;
        }

        return OperatingSystem.IsMacOS() ? HostSystem.MacOS : HostSystem.Linux;
    }

    /// <summary>Looks for the app in the system and the user installation, without starting flatpak.</summary>
    public bool IsFlatpakInstalled(string applicationId)
    {
        string user = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "flatpak", "app", applicationId);
        string system = Path.Combine("/var/lib/flatpak/app", applicationId);
        return Directory.Exists(user) || Directory.Exists(system);
    }
}
