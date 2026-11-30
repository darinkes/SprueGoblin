# SprueGoblin

A desktop catalog for 3D-printable miniatures: it scans a folder of
downloaded model files, shows them with previews, makes them searchable and
opens the parts you pick in the slicer.

> Status: **just started**. The app builds, publishes as a Native AOT
> executable and shows an empty window. The scanner and the catalog come
> next; the plan is in [AGENTS.md](AGENTS.md).

## Build

Requirements: .NET 10 SDK and, for the Native AOT publish, the system's
native toolchain: Visual Studio 2022 with the *Desktop development with
C++* workload on Windows, `clang` and the zlib headers on Linux, the Xcode
command line tools on macOS.

```powershell
dotnet build
dotnet test
./tools/publish.ps1             # Native AOT build into publish/<rid>/
```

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
