<p align="center">
  <img src="design/brand/banner.png" width="100%"
       alt="SprueGoblin: a goblin with sprue cutters in one hand and a sprue in the other">
</p>

# SprueGoblin

A desktop catalog for 3D-printable miniatures: it scans a folder of
downloaded model files, shows them with previews, makes them searchable and
opens the parts you pick in the slicer.

> Status: **usable on Windows**. It scans a model folder, renders a
> preview of every part, shows the kits as a searchable, filterable grid
> and opens the parts you pick in Bambu Studio. Claude-made tags and
> descriptions come next; the plan is in [design/plan.md](design/plan.md).

## Build

Requirements: .NET 10 SDK.

```powershell
dotnet build
dotnet test
./tools/publish.ps1             # published app in publish/<rid>/
```

The publish script makes one self-contained executable that runs without
an installed .NET. It needs only the SDK and can publish for another
system, e.g. `./tools/publish.ps1 -Runtime linux-x64`.

Run: `dotnet run --project src/SprueGoblin.App`

To try it on a model folder without touching your settings:
`SprueGoblin --folder <models> --data <any empty folder>`

## Layout

| Path | What |
|---|---|
| `src/SprueGoblin.App` | Avalonia UI (views, view models) |
| `src/SprueGoblin.Core` | App data and settings, the scanner and the catalog; later the slicer launcher |
| `src/SprueGoblin.Meshes` | Mesh readers and the software renderer for previews |
| `tests/SprueGoblin.Tests` | xUnit v3 tests |
| `tools/` | Publish script; `build-brand.cs` renders the icon and mascot |
| `design/` | The plan; `brand/` holds the icon, mascot and banner as SVG |
