using SprueGoblin.Core.Platform;

namespace SprueGoblin.Tests.Platform;

public sealed class SystemCommandsTests
{
    private static readonly string[] s_files = ["/models/a b/body.stl", "/models/a b/head.stl"];

    [Fact]
    public void Slicer_OnWindows_IsBambuStudioInProgramFiles()
    {
        var environment = new FakeEnvironment(HostSystem.Windows) { ProgramFiles = @"C:\Program Files" };
        environment.Existing.Add(@"C:\Program Files\Bambu Studio\bambu-studio.exe");

        SystemCommand? command = SlicerCommands.Open(environment, slicerPath: null, s_files);

        Assert.Equal(new SystemCommand(@"C:\Program Files\Bambu Studio\bambu-studio.exe", s_files), command);
    }

    [Fact]
    public void DefaultSlicer_SaysWhereItWasFound()
    {
        var windows = new FakeEnvironment(HostSystem.Windows) { ProgramFiles = @"C:\Program Files" };
        windows.Existing.Add(@"C:\Program Files\Bambu Studio\bambu-studio.exe");
        var mac = new FakeEnvironment(HostSystem.MacOS);
        mac.Existing.Add("/Applications/BambuStudio.app");
        var linux = new FakeEnvironment(HostSystem.Linux) { InstalledFlatpaks = [SlicerCommands.BambuStudioFlatpak] };
        linux.OnPath.Add("flatpak");

        Assert.Equal(@"C:\Program Files\Bambu Studio\bambu-studio.exe", SlicerCommands.DefaultLocation(windows));
        Assert.Equal("/Applications/BambuStudio.app", SlicerCommands.DefaultLocation(mac));
        Assert.Equal("flatpak com.bambulab.BambuStudio", SlicerCommands.DefaultLocation(linux));
        Assert.Null(SlicerCommands.DefaultLocation(new FakeEnvironment(HostSystem.Windows) { ProgramFiles = @"C:\Program Files" }));
    }

    [Fact]
    public void Slicer_OnWindows_WhenNotInstalled_IsUnavailable()
    {
        var environment = new FakeEnvironment(HostSystem.Windows) { ProgramFiles = @"C:\Program Files" };

        Assert.Null(SlicerCommands.Open(environment, slicerPath: null, s_files));
    }

    [Fact]
    public void Slicer_OnMacOS_IsOpenedAsAnApp()
    {
        var environment = new FakeEnvironment(HostSystem.MacOS);
        environment.Existing.Add("/Applications/BambuStudio.app");

        SystemCommand? command = SlicerCommands.Open(environment, slicerPath: null, s_files);

        Assert.Equal(new SystemCommand("open", ["-a", "/Applications/BambuStudio.app", .. s_files]), command);
    }

    [Fact]
    public void Slicer_OnLinux_PrefersTheOneOnThePath()
    {
        var environment = new FakeEnvironment(HostSystem.Linux);
        environment.OnPath.Add("bambu-studio");
        environment.OnPath.Add("flatpak");

        SystemCommand? command = SlicerCommands.Open(environment, slicerPath: null, s_files);

        Assert.Equal(new SystemCommand("bambu-studio", s_files), command);
    }

    [Fact]
    public void Slicer_OnLinux_FallsBackToFlatpakWithFileForwarding()
    {
        // The flatpak sandbox can't see files outside the home folder unless they are forwarded.
        var environment = new FakeEnvironment(HostSystem.Linux) { InstalledFlatpaks = ["com.bambulab.BambuStudio"] };
        environment.OnPath.Add("flatpak");

        SystemCommand? command = SlicerCommands.Open(environment, slicerPath: null, s_files);

        Assert.Equal(new SystemCommand("flatpak", ["run", "--file-forwarding", "com.bambulab.BambuStudio", "@@", .. s_files, "@@"]), command);
    }

    [Fact]
    public void Slicer_FromTheSettings_WinsOnAnySystem()
    {
        var environment = new FakeEnvironment(HostSystem.Linux);
        environment.Existing.Add("/opt/OrcaSlicer/orca-slicer");

        SystemCommand? command = SlicerCommands.Open(environment, "/opt/OrcaSlicer/orca-slicer", s_files);

        Assert.Equal(new SystemCommand("/opt/OrcaSlicer/orca-slicer", s_files), command);
    }

    [Fact]
    public void Slicer_FromTheSettings_AsMacApp_IsOpenedAsAnApp()
    {
        var environment = new FakeEnvironment(HostSystem.MacOS);
        environment.Existing.Add("/Applications/OrcaSlicer.app");

        SystemCommand? command = SlicerCommands.Open(environment, "/Applications/OrcaSlicer.app", s_files);

        Assert.Equal(new SystemCommand("open", ["-a", "/Applications/OrcaSlicer.app", .. s_files]), command);
    }

    [Fact]
    public void Slicer_FromTheSettings_ThatIsGone_IsUnavailable()
    {
        var environment = new FakeEnvironment(HostSystem.Windows) { ProgramFiles = @"C:\Program Files" };
        environment.Existing.Add(@"C:\Program Files\Bambu Studio\bambu-studio.exe");

        Assert.Null(SlicerCommands.Open(environment, @"D:\Tools\gone.exe", s_files));
    }

    [Fact]
    public void Reveal_OnWindows_SelectsTheFileInExplorer()
    {
        var environment = new FakeEnvironment(HostSystem.Windows);

        SystemCommand command = RevealCommands.Reveal(environment, @"C:\My Minis\Kit\body.stl");

        // Explorer reads its own command line: quoted as a whole, "/select,…" opened the Documents folder instead.
        Assert.Equal("explorer.exe", command.FileName);
        Assert.Equal(@"/select,""C:\My Minis\Kit\body.stl""", command.StartInfo().Arguments);
    }

    [Fact]
    public void Arguments_ArePassedOneByOne()
    {
        var command = new SystemCommand("bambu-studio", [@"C:\My Minis\a.stl", "b.stl"]);

        Assert.Equal([@"C:\My Minis\a.stl", "b.stl"], command.StartInfo().ArgumentList);
    }

    [Fact]
    public void Reveal_OnMacOS_UsesOpenR()
    {
        SystemCommand command = RevealCommands.Reveal(new FakeEnvironment(HostSystem.MacOS), "/Minis/Kit/body.stl");

        Assert.Equal(new SystemCommand("open", ["-R", "/Minis/Kit/body.stl"]), command);
    }

    [Fact]
    public void Reveal_OnLinux_AsksTheFileManagerToShowTheFile()
    {
        var environment = new FakeEnvironment(HostSystem.Linux);
        environment.OnPath.Add("dbus-send");

        SystemCommand command = RevealCommands.Reveal(environment, "/home/me/Minis/a b/body.stl");

        Assert.Equal(
            new SystemCommand("dbus-send",
            [
                "--session", "--dest=org.freedesktop.FileManager1", "--type=method_call",
                "/org/freedesktop/FileManager1", "org.freedesktop.FileManager1.ShowItems",
                "array:string:file:///home/me/Minis/a%20b/body.stl", "string:",
            ]),
            command);
    }

    [Fact]
    public void Reveal_OnLinux_WithoutDbus_OpensTheFolder()
    {
        SystemCommand command = RevealCommands.Reveal(new FakeEnvironment(HostSystem.Linux), "/home/me/Minis/Kit/body.stl");

        Assert.Equal(new SystemCommand("xdg-open", ["/home/me/Minis/Kit"]), command);
    }

    private sealed class FakeEnvironment(HostSystem system) : ISystemEnvironment
    {
        public HostSystem System { get; } = system;

        public string ProgramFiles { get; init; } = "";

        public string[] InstalledFlatpaks { get; init; } = [];

        public HashSet<string> Existing { get; } = [];

        public HashSet<string> OnPath { get; } = [];

        public bool Exists(string path)
        {
            return Existing.Contains(path);
        }

        public bool IsOnPath(string program)
        {
            return OnPath.Contains(program);
        }

        public bool IsFlatpakInstalled(string applicationId)
        {
            return InstalledFlatpaks.Contains(applicationId);
        }
    }
}
