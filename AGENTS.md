# SprueGoblin — Agent Guide

Guidance for coding agents (and humans) working on this repository.

## Project Context

SprueGoblin is a desktop catalog for 3D-printable miniatures. It scans a
folder full of downloaded model files (STL, OBJ, 3MF), groups them into
kits, renders previews, makes everything searchable and opens the chosen
parts in the slicer (Bambu Studio first). It is a .NET 10 Avalonia app
using MVVM, published as a Native AOT single executable. It is the sibling
of a sibling app and follows the same conventions.

- **Platforms:** developed on Windows; must also run on Linux and macOS.
  Nothing may be Windows-only without an `OperatingSystem` guard and an
  equivalent for the other two.
- **The library is read-only.** SprueGoblin never moves, renames, deletes
  or writes files in a model folder. Its own data (catalog, thumbnails,
  settings) lives in the system's app data folder.
- **AI is optional.** Everything works without an API key; Claude only
  adds faction, unit type, tags and descriptions on top.

### Roadmap

| Step | Content | Status |
|------|---------|--------|
| 0 | Skeleton, AOT build, check of the Anthropic SDK under AOT | done |
| 1 | Scanner, kit grouping, SQLite catalog with full-text search, metadata from names and README files | next |
| 2 | Mesh readers (STL, OBJ, 3MF) and the thumbnail renderer | open |
| 3 | UI: library grid, filters, kit page; open parts in the slicer | open |
| 4 | Claude enrichment: dry-run cost estimate, sample, batch run | open |
| 5 | Extras: turntable preview, ZIP browsing, duplicate report, favourites, print log | open |

What a real library looks like (measured on the maintainer's, 54 GB):

- Files lie about their type. Of 2,237 `.stl` files only 1,628 were
  meshes: 528 were PNG previews with the wrong extension (Thingiverse
  downloads, in `images\`) and 81 were macOS `__MACOSX\._*` junk. Classify
  by file header, never by extension.
- Those PNG previews are useful: `images\card_preview_<name>.stl` is the
  picture of `files\<name>.stl`.
- Meshes are big: median 8 MB, up to 440 MB and several million triangles.
  Read them as streams; never load a library into memory.
- Fewer than half the kits ship a picture, so previews must be rendered.
- Three download layouts occur (Thingiverse `files\` + `images\` +
  README/LICENSE, Cults `<slug><date>-<hash>\<creator>\<slug>\`, and plain
  folders), plus loose files next to the kit folders.
- "Supported" variants carry resin supports. For a filament printer the
  unsupported files are the useful ones.

## Tech Stack

- **.NET 10** / C# 14, central package management (`Directory.Packages.props`)
- **Avalonia 12** with compiled bindings (`x:DataType` everywhere)
- **CommunityToolkit.Mvvm 8.4** — `[ObservableProperty]` partial properties,
  `[RelayCommand]`
- **SQLite** (`Microsoft.Data.Sqlite`, plain SQL, FTS5) for the catalog,
  from step 1; settings as JSON via a source-generated serializer
- **SkiaSharp** (already shipped with Avalonia) to encode thumbnails, from
  step 2; the renderer itself is a software rasterizer, so previews need no
  GPU and look the same on every system
- **xUnit v3** on the Microsoft Testing Platform (see `global.json`)
- **Native AOT** publish; every shipped project is `IsAotCompatible` and
  warnings fail the build

## Layout

```
src/
  SprueGoblin.App/       Avalonia UI
    Resources/           UI texts: <Area>Strings.resx (English), Texts helper
    Services/            AppServices (the long-lived services)
    Styles/              Tokens.axaml: every colour, size and radius
    ViewModels/          MainWindow
    Views/               MainWindow
    App.axaml(.cs)       Composition root: services and view models wired by hand
  SprueGoblin.Core/      No UI. App data paths and settings; from step 1 the
                         scanner, kit grouping, catalog and slicer launcher
tests/SprueGoblin.Tests/ xUnit v3 tests for Core and the view models
tools/                   publish.ps1 (AOT)
```

Planned with step 2: `src/SprueGoblin.Meshes/` (no UI) for the mesh readers
and the renderer. Dependencies point inwards: App → Meshes → Core. Core and
Meshes never reference Avalonia.

## Commands

```powershell
dotnet build                               # must stay at 0 warnings (they are errors)
dotnet test
dotnet run --project src/SprueGoblin.App
dotnet format --verify-no-changes
./tools/publish.ps1                        # Native AOT build into publish/<rid>/
```

Testing with a real library: `SprueGoblin --folder <path>` uses that model
folder for one session without changing the saved settings.
App data lives in `%LOCALAPPDATA%\SprueGoblin` (Linux:
`~/.local/share/SprueGoblin`, macOS: `~/Library/Application Support/SprueGoblin`);
`--data <path>` uses another folder for it, so trial runs leave the user's
catalog and settings alone. Use both together when trying things out.

## Coding Standards

Follow the Microsoft C# coding conventions and identifier naming rules.
`.editorconfig` encodes the checkable parts and `EnforceCodeStyleInBuild`
turns violations into build errors. **Readable code beats clever code.**

- `var` only when the type is apparent from the right side (`new Foo()`);
  never for `foreach` loop variables
- Always braces; one statement and one declaration per line
- Comments on their own line, as full sentences (capital letter, period);
  explain *why*, not *what*
- Naming: `_camelCase` private fields, `s_camelCase` private static fields,
  PascalCase constants; descriptive names, no abbreviations like `p`, `r`, `m`
- Catch specific exceptions (`catch (Exception e) when (e is ...)`), never bare
- Prefer small named methods over dense one-liners and stacked ternaries
- File-scoped namespaces, `sealed` classes where possible

### Texts

- Never hard-code text the user sees. Add it to the area's `*Strings.resx`
  and use `{x:Static res:CommonStrings.Key}` in AXAML or `CommonStrings.Key`
  in code; `Texts.Format` and `Texts.ForCount` fill in values and counts.
- English only for now. German follows a sibling app's scheme
  (`<Area>Strings.de.resx`) once the UI has settled.

### MVVM rules

- View models are UI-agnostic: no `Window`, `Dispatcher` or dialogs; put
  those behind interfaces the view layer implements.
- Code-behind only for view concerns (`InitializeComponent`, focus, gestures)
- `[ObservableProperty]` on partial properties; async commands return `Task`
- Mutate bound collections on the UI thread only

### Native AOT rules

- No reflection: `LibraryImport` for P/Invoke, source-generated JSON and regex,
  compiled bindings only (no `{ReflectionBinding}`), `XmlReader` instead of
  XML serializers
- Before adding a NuGet package, publish with it and run the result: a
  package that only declares `netstandard2.0` or `net8.0` says nothing
  about AOT (see Gotchas)
- After UI changes, smoke-test the AOT build (`./tools/publish.ps1`), not
  just `dotnet run`

### Cross-platform rules

- Paths: `Path.Combine`, never a literal `\`. In the catalog, store paths
  relative to the library root with `/`, and keep their case: Linux file
  systems are case-sensitive, so `Body.STL` and `body.stl` can both exist.
- Compare file extensions ignoring case.
- Anything that talks to the system (finding the slicer, revealing a file
  in the file manager, keeping an API key safe) goes behind an interface
  in Core with one implementation per system, chosen by `OperatingSystem`.
- In the UI, platform services come from `TopLevel` (`StorageProvider`,
  `Launcher`, `Clipboard`).

## Commit Messages

Match the maintainer's style:

- Subject: imperative, no `feat:`-style prefix, no trailing period, short
- Blank line, then a body **hard-wrapped at 72 characters** — prose that
  explains why and the context, not a list of edited files
- Trivial changes: subject only
- Small, reviewable commits; each one should build on its own

## Gotchas

- **The official Anthropic SDK does not work under Native AOT.** Measured
  with `Anthropic` 13.14.0 on .NET 10: publishing reports 3,657 trim and
  AOT warnings (IL2026/IL3050), all from reflection-based
  `System.Text.Json`, and the app crashes on the first
  `new MessageCreateParams { Model = ... }`, before any request is sent.
  Turning reflection-based JSON back on only moves the crash into the
  SDK's converters. So step 4 talks to the Messages and Batches endpoints
  with `HttpClient` and source-generated JSON, the way a sibling app talks to
  YouTube. Check again when the SDK declares `IsAotCompatible`.
- **AOT link fails with "vswhere.exe not found":** the ILCompiler needs
  `vswhere` on PATH; `tools/publish.ps1` handles it.
- **Slow lists from styles** (learned in a sibling app): no `ContainerQuery`
  and no `:is(Control).x` selectors where they reach the cards of a grid.
  Avalonia then watches every element of every item. Name the control type
  (`TextBlock.x`). A library has thousands of parts, so measure the grid
  with a real one after list changes.
- **CI is untested until the repository is on GitHub:** the workflow
  builds on Windows, Linux and macOS, but has never run. Expect to fix
  small things on its first run (for example the native toolchain on the
  Linux runner).
