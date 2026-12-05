# SprueGoblin — Agent Guide

Guidance for coding agents (and humans) working on this repository.

## Project Context

SprueGoblin is a desktop catalog for 3D-printable miniatures. It scans a
folder full of downloaded model files (STL, OBJ, 3MF), groups them into
kits, renders previews, makes everything searchable and opens the chosen
parts in the slicer (Bambu Studio first). It is a .NET 10 Avalonia app
using MVVM, published with Native AOT: one native executable next to the
native libraries it loads, installed and updated by Velopack.

- **Platforms:** developed on Windows; must also run on Linux and macOS.
  Nothing may be Windows-only without an `OperatingSystem` guard and an
  equivalent for the other two.
- **The library is read-only.** SprueGoblin never moves, renames, deletes
  or writes files in a model folder. Its own data (catalog, thumbnails,
  settings) lives in the system's app data folder.
- **AI is optional.** Everything works without an API key; Claude only
  adds faction, unit type, tags and descriptions on top.
- **No publisher's names, no trace of a real library.** Games Workshop's
  guidelines forbid fan apps based on their settings and claim the names
  of their factions, units and characters. So the app ships none: the
  factions, unit types, units and notes the AI uses are the user's own
  answer guide (`answer-guide.txt` in the app data folder, see
  `AnswerGuideText`). Code, tests, docs and screenshots use invented
  names only, and nothing from the maintainer's library (folders, file
  names, kit titles, creators, links) goes into the repository.
  The one exception, the maintainer's decision: `guides/` holds
  ready-to-import faction lists for a few games, with faction names
  only (no units, no stand-ins, no notes) under a header saying they
  are unofficial and not endorsed. They go on the release page, never
  into the installer or the app.

### Roadmap

The full plan, with what each step contains and when it is done, is in
[design/plan.md](design/plan.md). Read it before starting a step, and
update the status here and there when a step is finished.

| Step | Content | Status |
|------|---------|--------|
| 0 | Skeleton, build, check of the Anthropic SDK | done |
| 0b | Take Native AOT out of the build files | done |
| 1 | Scanner, kit grouping, SQLite catalog with full-text search, metadata from names and README files | done |
| 2 | Mesh readers (STL, OBJ, 3MF) and the thumbnail renderer | done |
| 3 | UI: library grid, filters, kit page; open parts in the slicer | done |
| 4 | AI enrichment: local model through an OpenAI-compatible API, then Claude; dry run, sample, full run | next |
| 5 | Extras: turntable preview, ZIP browsing, duplicate report, favourites, print log | open |
| 6 | Reporting problems: app log, "Report a problem", the AI's question and answer per kit | done |

What a real library looks like (measured on the maintainer's, 54 GB):

- Files lie about their type. Of 2,237 `.stl` files only 1,628 were
  meshes: 528 were PNG previews with the wrong extension (Thingiverse
  downloads, in `images\`) and 81 were macOS `__MACOSX\._*` junk. Of 35
  `.obj` files, 12 were previews too. Classify by file header, never by
  extension.
- Those PNG previews are useful: `images\card_preview_<name>.stl` is the
  picture of `files\<name>.stl`, and so is `images\<name>.png`.
  `images\<hash>_preview_featured.jpg` shows the whole kit.
- 142 kits, 1,655 meshes, 1,475 pictures. 118 sets of identical meshes,
  95 of them "(1)" copies inside one big kit.
- Thingiverse READMEs come in three shapes, some with Go formatting bugs
  (`{name %!s(bool=true)}`); `ThingiverseFiles` has a sample of each in
  its tests.
- Meshes are big: median 8 MB, up to 440 MB and several million triangles.
  Read them as streams; never load a library into memory.
- Fewer than half the kits ship a picture, so previews must be rendered.
  The whole library is about 930 million triangles (1,365 distinct
  meshes); rendering it takes about a minute on a 24-thread CPU, and
  the CPU is the limit, not the disk.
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
- **Claude** for the enrichment is parked (no API key yet). When it comes,
  it talks to the Messages API through `HttpClient` and source-generated
  JSON, like the OpenAI-compatible provider: the official `Anthropic`
  package does not work under Native AOT (see Gotchas)
- **xUnit v3** on the Microsoft Testing Platform (see `global.json`)
- **Publish:** Native AOT (`PublishAot` in the App project,
  `IsAotCompatible` on the libraries through `Directory.Build.targets`);
  warnings fail the build. Measured on Windows: 51 MB in all, 31 MB of it
  the executable, window after 0.38 s (the single-file ReadyToRun build
  before it: 140 MB, 0.68 s)

## Layout

```
src/
  SprueGoblin.App/       Avalonia UI
    Assets/              App icon and mascot, rendered from design/brand
    Resources/           UI texts: <Area>Strings.resx (English) and
                         <Area>Strings.de.resx (German), Texts helper
    Services/            AppServices (the long-lived services)
    Styles/              Tokens.axaml: every colour, size and radius
    ViewModels/          Main window, library (+ filters, AI run), kit page,
                         settings
    Views/               The same pages in AXAML
    App.axaml(.cs)       Composition root: services and view models wired by hand
  SprueGoblin.Core/      No UI. App data paths and settings
    Scanning/            File classifier, name heuristics, README readers,
                         library layout, kit analyzer, fingerprints, scanner
    Catalog/             CatalogDatabase: SQLite with FTS5; mesh facts and
                         AI answers stored by kit content
    Enrichment/          What a model is asked and how its answer is read
                         (prompt, schema), request builder, runner
    Diagnostics/         The app log (logs/SprueGoblin.log in the data
                         folder) and its start entry
  SprueGoblin.Meshes/    No UI. STL/OBJ/3MF readers, software renderer,
                         WebP via SkiaSharp, preview store and worker
  SprueGoblin.Enrichment/ No UI. Providers: OpenAI-compatible servers
                         (Ollama and others), server search; Claude follows
    BuiltIn/             The built-in AI: downloads, installer, llama.cpp's
                         server as a separate process, its enricher
tests/SprueGoblin.Tests/ xUnit v3 tests for Core, Meshes, Enrichment and the
                         view models; Meshes/Expected holds renders checked
                         by eye; RealLibraryTests run by hand against a real
                         library
guides/                  Ready-to-import faction lists for the AI guide (see
                         above); attached to releases, not installed
tools/                   publish.ps1, pack.ps1 (Velopack); build-brand.cs renders the
                         brand art
docs/                    The website (GitHub Pages): start, privacy, code signing
design/                  plan.md: the plan, step by step; i18n.md: languages
  brand/                 Icon, small icon, mascot and banner as SVG
```

App references everything, Meshes and Enrichment reference Core, and only
App references Avalonia.

Renders are compared with the pictures in `tests/.../Meshes/Expected`. To
renew them after a deliberate change to the renderer, set
`SPRUEGOBLIN_UPDATE_EXPECTED` to that folder, run the tests, look at
every picture, and raise `PreviewStore.RendererVersion` so existing
previews are rendered again.

The icon, mascot and README banner are drawn by hand as SVG in
`design/brand`. After changing one, run `dotnet run tools/build-brand.cs`
from the repository root: it writes the `.ico` and PNGs into
`src/SprueGoblin.App/Assets` and `design/brand`. Sizes below 48 pixels
use `icon-small.svg`, since the full drawing turns to mush there.

## Commands

```powershell
dotnet build                               # must stay at 0 warnings (they are errors)
dotnet test
dotnet run --project src/SprueGoblin.App
dotnet format --verify-no-changes
./tools/publish.ps1                        # published app in publish/<rid>/
./tools/pack.ps1 -Version 0.1.0            # Setup.exe, portable zip, update packages in releases/
```

Testing with a real library: `SprueGoblin --folder <path>` uses that model
folder for one session without changing the saved settings.
App data lives in `%LOCALAPPDATA%\SprueGoblin` (Linux:
`~/.local/share/SprueGoblin`, macOS: `~/Library/Application Support/SprueGoblin`);
`--data <path>` uses another folder for it, so trial runs leave the user's
catalog and settings alone. Use both together when trying things out.

`RealLibraryTests` classify, analyze and scan a real library (read-only,
into a temporary catalog) and print the numbers. They are explicit, so
`dotnet test` skips them:

```powershell
$env:SPRUEGOBLIN_LIBRARY = '<path>'
dotnet build
tests/SprueGoblin.Tests/bin/Debug/net10.0/SprueGoblin.Tests -class SprueGoblin.Tests.RealLibraryTests -explicit only -showLiveOutput
```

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

### Texts and languages

SprueGoblin speaks English and German; [design/i18n.md](design/i18n.md) has
the details, the German style guide and the glossary.

- Never hard-code text the user sees. Add it to the area's `*Strings.resx`
  and `*Strings.de.resx` and use `{x:Static res:CommonStrings.Key}` in AXAML
  or `CommonStrings.Key` in code; `Texts.Format` and `Texts.ForCount` fill in
  values and counts.
- The log is the exception: its entries are English in every language,
  with invariant numbers, so a report from any user reads the same. Write
  them through `IAppLog` with a one-word area ("Scan", "AI", "Crash").
  Bulky details (the AI's questions and replies) are `Debug` entries,
  written only while the user has the detailed log on; check
  `IsDetailed` before building one.
- Write the German, don't translate it: "du", short, natural for German
  hobbyists, keeping the English words they use (Kit, Slicer, Supports,
  Tags). `TranslationTests` catch a missing German text, other
  placeholders and "Sie".
- Check new texts in both languages in the app (`--data` on a folder whose
  `settings.json` has `"Language": "de"`), at the real widths.

### MVVM rules

- View models are UI-agnostic: no `Window`, `Dispatcher` or dialogs; put
  those behind interfaces the view layer implements.
- Code-behind only for view concerns (`InitializeComponent`, focus, gestures)
- `[ObservableProperty]` on partial properties; async commands return `Task`
- Mutate bound collections on the UI thread only

### Reflection, AOT and trimming

- The app is published with Native AOT, so nothing may need reflection:
  compiled bindings only (no `{ReflectionBinding}`), source-generated JSON
  for every type that is serialised, `[GeneratedRegex]`, `LibraryImport`
  for P/Invoke. The analyzers run on every build and their warnings are
  errors, so a reflection-based call fails the build where it is written.
- A package is fine only if it is AOT-compatible: check with an AOT
  publish (0 warnings) before adding one.
- After UI changes, smoke-test the published app (`./tools/publish.ps1`),
  not just `dotnet run`: the native build differs in how native libraries
  are loaded and fails where reflection slipped through.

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

## Releases

- The version lives in `Directory.Build.props`; a release tag (`v0.1.0`)
  overrides it in the build. Bump it in its own commit.
- Pushing a tag `v*.*.*` (or starting the Release workflow by hand) builds,
  tests, publishes with Native AOT, packs with Velopack and uploads a
  **draft** release with Setup.exe, the portable zip and a delta update
  against the previous release. Installed copies only see it once the
  maintainer publishes the draft. Releases need the maintainer's go-ahead.
- Velopack's pack ID is `SprueGoblin.App`. Never change it: installed
  copies find their updates by it, and it must differ from the data
  folder's name, since uninstalling deletes `%LOCALAPPDATA%\<packId>`.
- `vpk` in the workflow and the `Velopack` package must be the same
  version.
- The website is `docs/`, published from `main` by GitHub Pages. Its
  screenshot shows a showcase library of CC0 models with invented names,
  never the maintainer's library.
- Downloads are not code signed; `docs/code-signing.html` explains the
  SmartScreen warning.

## Commit Messages

Match the maintainer's style:

- Subject: imperative, no `feat:`-style prefix, no trailing period, short
- Blank line, then a body **hard-wrapped at 72 characters** — prose that
  explains why and the context, not a list of edited files
- Trivial changes: subject only
- Small, reviewable commits; each one should build on its own

## Gotchas

- **The Anthropic SDK and Native AOT don't mix.** Measured with
  `Anthropic` 13.14.0 on .NET 10: an AOT publish reports 3,657 trim and
  AOT warnings (IL2026/IL3050), all from reflection-based
  `System.Text.Json`, and the app crashes on the first
  `new MessageCreateParams { Model = ... }`. `PublishAot` in the project
  file causes the same crash in `dotnet run`, because it switches
  reflection-based JSON off. Without it, a request with an image and a
  JSON schema reached the API (answered with 401 for a made-up key; no
  request with a real key has been made yet). This is why step 0b dropped
  AOT; it came back once Claude was parked and no package needed
  reflection. Until the SDK declares `IsAotCompatible`, a Claude provider
  uses `HttpClient` and source-generated JSON.
- **"Could not read" is not "deleted".** The scanner keeps catalog
  entries below folders it can't list and for files it can't open, and
  doesn't save a library that suddenly shows no kits. Keep it that way
  in anything that removes rows: user edits hang on them.
- **Parts can lie inside a ZIP:** their path names the archive and the
  entry, `kit/parts.zip!/arms/arm.stl` (`LibraryArchives`). Open library
  files through `LibraryFiles` (`OpenSequential`, `OpenSeekable`,
  `Exists`), never with `File.*`: an entry can only be read front to
  back, and a program that needs a real file gets one from
  `LibraryFiles.Materialize`, unpacked into the app's own cache.
- **Not every dot folder is junk:** the maintainer's library has a real
  folder called `.blend`. Junk folders are a fixed list in
  `FileClassifier.IsJunkFolder`.
- **Slow lists from styles:** no `ContainerQuery`
  and no `:is(Control).x` selectors where they reach the cards of a grid.
  Avalonia then watches every element of every item. Name the control type
  (`TextBlock.x`). A library has thousands of parts, so measure the grid
  with a real one after list changes.
- **Async commands rethrow on the UI thread.** CommunityToolkit's
  `AsyncRelayCommand` rethrows even its own cancellation there, which
  ends the app. A cancellable command catches `OperationCanceledException`
  when its token was cancelled (see `LibraryViewModel.RefreshAsync`).
- **Bambu Studio:** it imports only one file type at a time (STL and OBJ
  together load nothing), and every start opens a new window instead of
  adding to the running one.
- **Driving the app for screenshots:** a click on an inactive window only
  activates it; click somewhere harmless first. Never send clicks or keys
  while a system prompt (firewall, UAC) or the maintainer may have the
  focus. Safer on Windows: UI Automation (invoke buttons and set text by
  their automation name) and `PostMessage` of mouse and key messages to
  the app's own window handle. Neither moves the cursor nor needs the
  focus, so no input can land in another window.
- **Local models through Ollama's `/v1` API:** thinking models think
  without end unless `reasoning_effort` is `"none"` (Qwen 3.5 wrote
  32,000 tokens of thoughts in nine minutes and no answer). A big model
  needs minutes for a large kit, longer than `HttpClient`'s default
  timeout of 100 seconds; take clients from
  `OpenAiCompatibleEnricher.CreateHttpClient`, which leaves the waiting
  to the enricher.
- **Changing the AI's question:** raise `EnrichmentPrompt.Version` when
  a change to the prompt or the answer schema makes earlier answers
  worth redoing; the library then marks those kits "Older answer". Keep
  the prompt's examples away from the kits of the ten-kit sample, or
  the models copy them and the sample looks better than it is. Read
  answers only through the `kit_answers` and `kit_answer_tags` views,
  which lay the user's corrections over them. Prompt runs are
  deterministic, but every change flips a few kits: compare commits on
  the 30-kit sample and keep a change only when it fixes a whole kind
  of mistake. With the built-in AI, runs vary a little between tries
  (the draft heads on the graphics card), so count totals rather than
  single kits.
- **The answer schema is a grammar, not a hint:** llama.cpp turns an
  `enum` into a grammar the model never reads. Without the names in
  the prompt, the model starts the name it has in mind and the grammar
  bends it to the first listed name that begins the same way. So every
  list the schema holds is also written into the prompt.
- **The built-in AI's server (llama.cpp):**
  - It rejects WebP pictures ("Failed to load image"), so the AI gets
    JPEG; Ollama had converted WebP silently.
  - Without gemma's draft heads (`--spec-type draft-mtp`) it answers at
    half Ollama's speed; Ollama passes them to its own llama.cpp.
  - The very first start compiles kernels for the card (137 s on an RTX
    2080 Ti), later starts take seconds.
  - `-np 1` keeps the whole 16k context for one request.
  - It allows every web origin, hence a new `--api-key` per start and
    `--cors-origins localhost`.
  - Pin a b-numbered release: the release marked "latest" held no
    programs.
- **CI builds on Windows and Linux only:** macOS is out of the matrix
  until a macOS build is due; its runners kept getting cancelled and
  turned every run red. Code must still stay portable to macOS (see
  Platforms above); nothing checks that until the job is back.
