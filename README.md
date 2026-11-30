# SprueGoblin

A desktop catalog for 3D-printable miniatures: it scans a folder of
downloaded model files, shows them with previews, makes them searchable and
opens the parts you pick in the slicer.

> Status: **just started**. The app builds and shows an empty window. The
> scanner and the catalog come next; the plan is in
> [design/plan.md](design/plan.md).

## Build

Requirements: .NET 10 SDK.

```powershell
dotnet build
dotnet test
./tools/publish.ps1             # published app in publish/<rid>/
```

The publish script still makes a Native AOT build, which also needs the
system's native toolchain (on Windows: Visual Studio 2022 with *Desktop
development with C++*). The next step of the plan replaces it with a
self-contained build that needs only the SDK.

Run: `dotnet run --project src/SprueGoblin.App`

To try it on a model folder without touching your settings:
`SprueGoblin --folder <models> --data <any empty folder>`

## Layout

| Path | What |
|---|---|
| `src/SprueGoblin.App` | Avalonia UI (views, view models) |
| `src/SprueGoblin.Core` | App data and settings; later the scanner, catalog and slicer launcher |
| `tests/SprueGoblin.Tests` | xUnit v3 tests |
| `tools/` | Publish script |
| `design/` | The plan |
