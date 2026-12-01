<p align="center">
  <img src="design/brand/banner.png" width="100%"
       alt="SprueGoblin: a goblin with sprue cutters in one hand and a sprue in the other">
</p>

# SprueGoblin

A desktop catalog for 3D-printable miniatures: it sorts a folder of
downloaded model files (STL, OBJ, 3MF) into kits, renders a preview of
every part, makes everything searchable and opens the parts you pick in
the slicer. An optional AI, built in or on your own server, names each
kit's faction and unit type and writes a description.

> Status: **early releases, Windows first**. Linux and macOS builds are
> planned; the plan is in [design/plan.md](design/plan.md).

## Download

Get the latest version from the
[releases page](https://github.com/darinkes/SprueGoblin/releases):
`SprueGoblin.App-win-Setup.exe` installs it for your user and keeps it up
to date; the portable zip runs from any folder and never checks for
updates. More on the [website](https://darinkes.github.io/SprueGoblin/).

The downloads are not code signed yet, so Windows SmartScreen may warn
before the first start: click **More info**, then **Run anyway**. See
[code signing](https://darinkes.github.io/SprueGoblin/code-signing.html).

SprueGoblin only reads your model folders; it never changes, moves or
deletes a file in them. It ships no game's factions: you list the ones
you play in the AI guide in the settings, or import a ready-made list of
faction names from [guides/](guides/) (also on the releases page) for
Warhammer 40,000, Age of Sigmar or The Old World. The lists are
unofficial and not endorsed by Games Workshop.

## Build

Requirements: .NET 10 SDK.

```powershell
dotnet build
dotnet test
./tools/publish.ps1             # published app in publish/<rid>/
./tools/pack.ps1 -Version 0.1.0 # Setup.exe, portable zip and update packages in releases/
```

The publish script builds the app with Native AOT: one native executable
and a few native libraries, no installed .NET needed. Native AOT needs
the system's own toolchain, so each system publishes for itself: on
Windows Visual Studio with "Desktop development with C++", on Linux clang
and the zlib headers, on macOS the Xcode command line tools. The pack
script needs Velopack's `vpk` tool
(`dotnet tool install -g vpk --version 1.2.161`).

Run: `dotnet run --project src/SprueGoblin.App`

To try it on a model folder without touching your settings:
`SprueGoblin --folder <models> --data <any empty folder>`

## Layout

| Path | What |
|---|---|
| `src/SprueGoblin.App` | Avalonia UI (views, view models) |
| `src/SprueGoblin.Core` | App data and settings, the scanner, the catalog, what the AI is asked, updates |
| `src/SprueGoblin.Meshes` | Mesh readers and the software renderer for previews |
| `src/SprueGoblin.Enrichment` | AI providers: OpenAI-compatible servers and the built-in AI |
| `tests/SprueGoblin.Tests` | xUnit v3 tests |
| `tools/` | Publish and pack scripts; `build-brand.cs` renders the icon and mascot |
| `docs/` | The website, published with GitHub Pages |
| `design/` | The plan; `brand/` holds the icon, mascot and banner as SVG |

## License

MIT, see [LICENSE](LICENSE).
