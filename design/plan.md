# SprueGoblin — Plan

The plan for building SprueGoblin, step by step. It is written so that a
new session can pick it up without the conversation it came from.
[AGENTS.md](../AGENTS.md) has the conventions and the facts about real
model libraries; this file has what to build and in which order.

Status: steps 0 to 3 are done. **Step 4 is next.**

## Goal

A desktop app that turns a folder full of downloaded miniature files into
a searchable catalog with previews, and opens the chosen parts in the
slicer (Bambu Studio first). The catalog can be rebuilt and updated at any
time. The model folder is never changed.

## Decisions

| Topic | Decision | Why |
|---|---|---|
| UI | Avalonia 12, MVVM with CommunityToolkit.Mvvm, compiled bindings | The maintainer's choice |
| Publish | Self-contained single-file executable, **not Native AOT** | See below |
| Claude | The official `Anthropic` NuGet package | The maintainer's choice: a working, maintained SDK matters more than AOT |
| Platforms | Windows first; Linux and macOS must work later | Nothing Windows-only without a guard |
| Conventions | See AGENTS.md | One way of working across the code |
| Wiring | By hand in `App.axaml.cs`, no DI container | The app is small |
| Tooling | dotnet-agent-kit skills, listed in CLAUDE.md | The maintainer's choice |
| AI | Optional: the app is fully usable without an API key | Scanning and previews must not cost money |

### Why not Native AOT

Step 0 built the app with Native AOT and then tested the
official Anthropic SDK (`Anthropic` 13.14.0) under it:

- Publishing a test app gave 3,657 trim and AOT warnings (IL2026/IL3050),
  all from reflection-based `System.Text.Json` inside the SDK.
- The published app crashed while building its first request. Turning
  reflection-based JSON back on moved the crash into the SDK's converters.
- With `<PublishAot>true</PublishAot>` in the project file, the SDK fails
  even in a plain `dotnet run`: that property switches reflection-based
  JSON off for every build of the project.
- With the property removed, the same request (an image, a text and a
  JSON schema for the answer) reached the API and came back as a typed
  `AnthropicUnauthorizedException`, as expected for a made-up key.

The alternative was a hand-written API client. The maintainer chose the
SDK. So AOT goes, and with it the rule that every package must be free of
reflection. A request with a real key has not been made yet.

What this costs: a larger download and a slower start than Native AOT
(measured in step 0b: a 140 MB executable that shows its window after
0.5 s, with ReadyToRun). What it gains besides the SDK: the app can be
published for Linux and macOS from Windows, since only Native AOT needs
the target system's toolchain.

**Reversed on 2026-12-01:** with Claude parked for lack of an API key, no
package needs reflection any more, and an AOT publish of the app reports
0 warnings. The app is published with Native AOT again: 51 MB instead of
140 MB, the window after 0.38 s instead of 0.68 s. The price is the one
above: each system publishes for itself, so the release builds run on
Windows, Linux and macOS runners. A Claude provider will call the API
through `HttpClient` with source-generated JSON.

## Architecture

```
src/
  SprueGoblin.App/         Avalonia UI: library grid, filters, kit page, settings
  SprueGoblin.Core/        No UI. Scanner, kit grouping, catalog, settings,
                           slicer launcher, the enrichment interface
  SprueGoblin.Meshes/      No UI. STL/OBJ/3MF readers, software renderer,
                           thumbnails (step 2)
  SprueGoblin.Enrichment/  No UI. Claude enrichment with the Anthropic SDK (step 4)
tests/SprueGoblin.Tests/
```

App references everything; Meshes and Enrichment reference Core; Core
references nothing of ours. Only App references Avalonia, and only
Enrichment references the Anthropic package, so that dependency stays in
one place.

### Catalog model

- **Library root**: a folder the user picked.
- **Collection**: a first-level folder below the root (the maintainer's
  are `cinder_soldier_generic`, `devils_cults`, `dusk_guard`).
- **Kit**: one download. A second-level folder, or a model file lying
  loose in a collection. This is the unit the user searches for.
- **Part**: one model file inside a kit (STL, OBJ, 3MF), also one inside a
  ZIP in the kit.
- **Image**: a picture that came with the kit, or a rendered preview.
- **Attachment**: anything else worth listing (ZIP, Lychee `.lys`,
  `.chitubox`, `.blend`, README).

The two-level rule is a starting point that fits the maintainer's library.
If a library is laid out differently, make the depth a setting rather than
guessing harder.

## Step 0 — Skeleton (done)

Repository, build settings, Core with app data paths and settings, the
Avalonia shell, the publish script, CI on three systems, the agent guide.

## Step 0b — Take Native AOT out of the build (done, later reversed)

The plan changed after step 0, so the build files still carry AOT
settings. Remove them before anything else, in one or two small commits:

1. `src/SprueGoblin.App/SprueGoblin.App.csproj`: remove `PublishAot` and
   `BuiltInComInteropSupport`.
2. `Directory.Build.targets`: it only sets `IsAotCompatible`; delete it.
3. `tools/publish.ps1`: publish self-contained and single-file
   (`--self-contained`, `PublishSingleFile`,
   `IncludeNativeLibrariesForSelfExtract`, `DebugType=none`). Drop the
   `vswhere` block. Do **not** add `PublishTrimmed`: trimming removes what
   the SDK's reflection-based JSON needs, the same failure as under AOT.
4. `.github/workflows/ci.yml`: rename the publish step.
5. `Directory.Build.props`: reword the comment on `TreatWarningsAsErrors`;
   keep the setting.

Done when: build has 0 warnings, tests pass, the published executable
starts with `--folder <library> --data <temporary folder>`, shows the
model folder and closes cleanly. Note the size of the output and the
start-up time in AGENTS.md; if the start is slow, try
`PublishReadyToRun` and measure again.

Result: without ReadyToRun the window appeared after 0.9 s (97 MB);
with it after 0.5 s (140 MB), so the script uses it. Single-file
compression on top gave 61 MB but 0.7 s; not used, since downloads get
zipped anyway.

## Step 1 — Scanner, kits and catalog (done)

Everything in Core, written test-first (`tdd` skill). Tests build small
libraries in temporary folders; they never read the real one.

**Classify files by header, not extension:**

| Kind | How to tell |
|---|---|
| Binary STL | Length equals 84 + 50 × the triangle count at offset 80 |
| ASCII STL | Starts with `solid` and is not a valid binary STL |
| PNG / JPEG | Magic bytes; this also catches previews named `.stl` |
| 3MF | ZIP that contains `3D/3dmodel.model` |
| OBJ | `.obj` extension with `v` and `f` lines |
| Junk | Anything in `__MACOSX`, any `._*` file (AppleDouble) |
| Attachment | Everything else |

**Group into kits** as described under "Catalog model". Clean the title:
`+` and `_` become spaces, a Cults suffix like `20240227-59-fbyn1g` and a
trailing `_stls` go away.

**Metadata without AI:**

- Thingiverse layout (`files\`, `images\`, `README.txt`, `LICENSE.txt`,
  `attribution_card.html`): creator, source URL, license, publish date.
- Cults layout (`<slug><date>-<n>-<hash>\<creator>\<slug>\`): creator,
  download date.
- Preview matching: `images\<size>_<kind>_<name>.<ext>` belongs to the
  part `<name>`; sizes seen are `tiny`, `small`, `medium`, `large`,
  `card`, `tinycard`, kinds `preview`, `thumb`, `display`. Prefer the
  largest. A second naming, `<hash>_<kind>_<size>.jpg`, carries no part
  name: those are pictures of the kit as a whole.
- Support status from the path: "Supported", "Presupported", "Unsupported".
- Part role from the file name: head, torso or body, arm, leg, backpack,
  shoulder, weapon, wing, shield, base; otherwise unknown.
- Triangle count of binary STLs, straight from the header.

**Catalog:** SQLite through `Microsoft.Data.Sqlite` with plain SQL and a
schema version with migrations. Tables for roots,
kits, parts, images, attachments and tags; an FTS5 index over kit title,
creator, tags, description and part names. Paths are stored relative to
the root, with `/`, case kept. What the user edits lives in its own
columns or tables, so a rescan never overwrites it.

**Incremental scan:** a file whose relative path, size and modified time
are unchanged is skipped. A fingerprint (size plus a hash of the first and
last 64 KB) recognises moved files and duplicate candidates without
reading 54 GB; a full hash is only computed to confirm duplicates. The
scan reports progress and can be cancelled.

Done when: scanning the maintainer's library gives numbers close to the
survey (about 142 kits; 1,628 STL meshes, 35 OBJ, 4 3MF; 528 mislabelled
previews attached as images; 81 junk files ignored; about 52 duplicate
pairs), a second scan finishes in seconds, and the full-text search finds
kits by title, creator and part name.

**Result** (the code is in `Core/Scanning` and `Core/Catalog`):

| | Survey | Scan |
|---|---|---|
| Kits | about 142 | 142 (including 4 empty Cults folders) |
| Meshes | 1,628 STL, 35 OBJ, 4 3MF | 1,628 STL, 23 OBJ, 4 3MF: 12 `.obj` files were previews too |
| Previews named `.stl` | 528 | 528, attached as pictures |
| Junk | 81 | 81 |
| Duplicates | about 52 pairs | 118 sets, confirmed by full hash; 95 inside `nether_files` |
| Time | | first scan 8 s, second 0.4 s (no file read) |

Where it differs from the plan above:

- One `files` table with a `kind` column instead of separate parts,
  images and attachments tables: the incremental scan works per file, and
  ids stay stable through upserts by path.
- Kinds found besides the table: GIF and WebP pictures, `.DS_Store`,
  `Thumbs.db` and `desktop.ini` as junk. STL and OBJ checks only run for
  their extensions (they have no magic bytes); a broken `.stl` is an
  attachment.
- Pictures named like a part (`images\Body.png` for `files\Body.stl`)
  belong to it too. Every size of one picture shares a key; the largest
  is marked as the one to show.
- A Thingiverse layout without URL (README, LICENSE, `files\`) still
  counts as Thingiverse. A Cults kit is recognised by its folder shape, so
  renamed outer folders work. "by @name" in a folder name and
  "- By name" in most part names give a creator.
- Duplicates are counted among meshes only; README and LICENSE files
  repeat across kits by nature.
- A code review hardened the scan against what real systems do: folders
  it can't read (permissions, macOS privacy settings) and locked files
  keep their catalog entries instead of counting as deleted; a library
  that suddenly looks empty (an unmounted drive) is not saved; junk
  folders (`__MACOSX`, `.git`, recycle bins) are never kits; cloud-only
  OneDrive/Dropbox files are not read, since that would download them;
  files are opened with full sharing. Roots can be forgotten
  (`ForgetRoot`), for a library moved to another drive.
- Not done yet: carrying the user's edits over when a kit folder is
  renamed (the kit gets a new id). Thumbnails and enrichment results will
  be stored by fingerprint, so they survive a rename anyway. A FIFO in a
  Linux library would block the scan; none has been seen.

## Step 2 — Meshes and thumbnails (done)

New project `SprueGoblin.Meshes`.

- **Readers** that stream triangles instead of loading files: binary STL,
  ASCII STL, OBJ (vertices and faces, polygons as fans, materials
  ignored), 3MF (`ZipArchive` and `XmlReader`; use an embedded thumbnail
  such as `Metadata/thumbnail.png` or `Metadata/plate_1.png` when there
  is one).
- **Facts per part:** bounding box in mm, triangle count, volume (only
  meaningful for closed meshes).
- **Renderer:** a software rasterizer with a depth buffer and simple
  lighting, orthographic, fitted to the bounding box. No GPU, so it runs
  headless and looks the same on every system. Two passes per file
  (bounds, then all views at once), so memory stays flat even for a
  440 MB mesh. Assume Z is up; a per-kit "rotate" override can follow.
- **Output per part:** one main view (three-quarter, about 512 px) and a
  2×2 contact sheet (front, both three-quarter views, back) as WebP,
  encoded with SkiaSharp. Avalonia 12.2.0 already ships SkiaSharp
  3.119.4; reference the same version.
- **Cache:** files in the thumbnail folder, named by fingerprint, rendered
  in the background with bounded parallelism, resumable.

Done when: every part of the maintainer's library has a preview, tests
compare renders of generated shapes (cube, pyramid) against expected
images with a tolerance, and about twenty real parts look right. Measure
the full run (about one billion triangles); it is expected to be limited
by disk speed.

**Result:** the whole library has previews. 1,365 distinct meshes (copies
share one) with 930 million triangles took 5 min 11 s with four renders
at a time, about 3 million triangles per second; none failed, and the
pictures take 70 MB (about 18 KB per main view, 48 KB per sheet). The
largest file is a 1 GB OBJ with 8.7 million triangles (23 s alone, most
of it parsing text twice). Twenty real parts were checked by eye in a
gallery (`RealLibraryTests.Render_Samples`) and look right, including
both 3MF flavours.

Later (2026-12-01), measured with `SPRUEGOBLIN_RENDER_PARALLELISM`: the
CPU is the limit, not the disk (a warm file cache changed nothing). One
render per thread but one, biggest files first, took the library from
5:05 to 1:37 on a 24-thread Ryzen; a tighter box around each triangle
(it visited fourteen samples per triangle drawn, mostly outside) and no
divisions per sample brought it to 1:02. The pictures stayed the same
but for rounding along a few edges.

Where it differs from the plan above:

- The embedded 3MF thumbnails are readable (`ThreeMfThumbnail`) but not
  used: a slicer's plate picture looks different from every other
  preview, and the facts need the mesh read anyway.
- Previews live in `thumbnails/v<renderer version>/`, named by
  fingerprint; the facts (or the error) live in the catalog's
  `mesh_previews` table (schema version 2). A mesh that can't be read is
  recorded and not tried again until the renderer version changes.
- Outlines: a dark line along the silhouette and on the near side of
  depth jumps, found by the second difference of the depth, so faces
  seen almost edge-on aren't drawn as edges.
- Not done: the per-kit "rotate" override. Every part seen so far stands
  with Z up.

## Step 3 — UI and slicer (done)

- **First run:** pick the model folder (folder picker from
  `TopLevel.StorageProvider`), scan with progress and cancel.
- **Library:** a virtualized grid of kit cards (preview, title, part
  count, badges), a search box, filters (collection, creator, source,
  file type, supported or not, part role; faction, unit type and tags once
  step 4 exists), sorting.
- **Kit page:** gallery of pictures and renders, metadata, source link,
  the parts with previews and check boxes, "Open in slicer", "Reveal in
  file manager". Title and tags can be edited.
- **Settings:** model folders, slicer path.
- **Slicer launcher** (interface in Core, one implementation per system,
  path can be overridden in the settings):
  - Windows: `%ProgramFiles%\Bambu Studio\bambu-studio.exe`
  - macOS: `/Applications/BambuStudio.app`, started with `open -a`
  - Linux: `bambu-studio` on the PATH, or
    `flatpak run com.bambulab.BambuStudio`

  The selected files are passed as arguments. Default the selection to
  unsupported files: the supported ones carry resin supports.
- Needed along the way: a window placement keeper, a dialog service, a
  UI dispatcher interface, the title bar colour (Windows only, behind a
  guard), FluentIcons.

Done when: every screen is checked in the published app with screenshots,
the grid stays fluid with the whole library, and parts open in Bambu
Studio.

To find out: whether a second "Open in slicer" adds to the running Bambu
Studio or starts another window, and whether dragging files from the app
onto the slicer works on each system. The button is the path that must
work everywhere; dragging is an extra.

**Result** (checked on Windows in the published app, screen by screen):

- First run with the folder picker; the library grid with covers (the
  kit's own picture, else the render of its largest unsupported part),
  search, filters (collection, creator, source, file type, supports,
  kind of part) and sorting; the kit page with pictures, parts with
  size and triangle count, selection, "Open in slicer" and "Show in
  folder"; renaming and tagging kits; the settings page; the window
  opening where it was left, with the app's colours in the title bar.
- Speed: with a fresh catalog the grid fills within about 30 s, since
  the cover parts are rendered first. The 578-part kit page shows its
  tiles after 0.4 s and all previews after 1.5 s.
- Closing during a scan or render cancels it, waits, and exits cleanly;
  it crashed before (the command rethrows the cancellation).
- Bambu Studio, answered by trying: it refuses to import different file
  types together ("please import multiple files with the same suffix")
  and then loads nothing, so a mixed selection sends the largest group
  of one type and says what is left. **Every "Open in slicer" starts a
  new Bambu Studio window**; it does not add to the running one. Its
  first start raised a Windows Firewall prompt for Bambu Studio itself.
- Not checked: Linux and macOS (the commands are worked out and tested
  for them, but nothing ran there), and dragging parts onto the slicer.
- Known weak spot: the part role guess from names, e.g. "saw drone 2
  no base" counts as a base; step 4 lets Claude correct roles.

## Step 4 — AI enrichment, local model first, then Claude (next)

New project `SprueGoblin.Enrichment` behind an interface from Core
(`IKitEnricher`: kit facts and pictures in, the structured answer out),
with two providers the user picks in the settings:

- **OpenAI-compatible endpoint** (endpoint URL, model name, optional
  key): one `HttpClient` client for Ollama, LM Studio, vLLM, llama.cpp's
  server and OpenAI itself. Pictures go in as images, the answer is held
  to a JSON schema. Built first: the maintainer runs Ollama with vision
  models on a laptop in the same network, so the prompt can be tuned at
  no cost.
- **Claude** through the official `Anthropic` package, as below; the only
  project that references it. Load the `claude-api` skill first and
  follow its C# reference.

Measured before building anything (2026-11-30, `qwen3.5:35b-a3b` on an
RTX Spark N1X laptop, through Ollama's API with a JSON schema): about
4 s per kit for a contact sheet plus the kit's facts, so the whole
library takes under 10 minutes and costs nothing. WebP pictures are
accepted. Quality from two samples: a clean unsupported part with a
neutral title was recognised well ("kneeling Cinder Legionnaire with a
blade"); the faction was too coarse ("Cinder" for Peat Walkers, which are
Dusk Guard), and a picture of a supported part was misread, so only
unsupported parts are sent where there is a choice. The ten-kit sample
is run through both providers and compared before deciding which one
does the whole library.

State on 2026-11-30, local provider done end to end: settings for the
server address and model, an "AI description" panel with a "Describe
with AI" button on the kit page, "Describe N kits with AI" in the
library's status bar (progress, time left, stop; three failures in a
row end the run), a faction filter, and the answers in the search
index. A file name that states a part's role (arm, leg, head, body,
backpack, shoulder, wing, shield) beats the model's answer.

The ten-kit sample (`Enrich_Sample`, reports per model), after the
prompt learnt the gods' armies and devils:

| | qwen3.5:35b-a3b | gemma4:31b-it-q8_0 |
|---|---|---|
| Time for ten kits | 3.4 min (5–58 s a kit) | 18.5 min (30–200 s a kit) |
| Whole library, estimated | about 50 min | about 4.4 h |
| Faction | 9 of 10; Peat Walkers as "Cinder Devils (Nettle)" | 10 of 10 |
| Proxy | Bogbloats as a "Nettle Devil Engine", nether as a Cinder Walker | Fetid Fly-drone, Hearth Golem: right |
| Unit type | "Bits" for three complete kits | right everywhere |
| Confidence | 0.85–0.95, also when wrong | 0.85–1.0, also when wrong |

The maintainer's first look at this UI asked for an explorer-like
library: a sidebar with folders and tags, tags instead of drop-downs,
an "AI" mark on described kits, and a queue to send chosen kits to the
AI. That rework is planned in [explorer.md](explorer.md) and comes
before the whole-library run.

Neither model gives a usable confidence. gemma is clearly better and
four to five times slower; qwen also called a Cinder Spawn a Kiln
Brass Behemoth, 95 % sure.

Decided (2026-11-30): gemma4:31b is the local model, and it answers in
the interface's language (description, tags and the parts' notes;
faction, unit type and proxy stay official English names). Development
checks the ten-kit sample only; the maintainer runs the whole library
as a beta tester. Then the same sample through Claude for comparison
(costs money: estimate and go-ahead first).

Later the same day, after the explorer rework: Claude is parked (no
API key yet), and the local side was made ready for users without a
laptop full of models:

- **Measured on a gaming card** (RTX 2080 Ti, 11 GB, Ollama, German):
  gemma4:12b about 13 s a kit with 10 of 10 factions; gemma4:26b about
  30 s a kit and no better. gemma4:12b is the suggestion for cards
  below 16 GB. Ollama's default context of 4,096 tokens cut most
  prompts without a word, so Ollama is asked through its own API with
  16,384.
- **Fixed lists:** the answer's faction comes from a list of the
  armies (devils per god), the unit type from the
  six; anything else is dropped. Free text had split Kiln's devils
  over three filters. The kit's folder path goes into the prompt.
- **Corrections:** the user can correct faction, unit type, proxy and
  description and take off the AI's tags, on any kit; corrections are
  stored apart from the answers and win over every later answer.
- **Finding a server:** Settings › AI looks for Ollama, LM Studio and
  llama.cpp's server on this computer, lists their models, marks those
  that can see pictures and picks a gemma model.
- **Cloud services** (2026-12-05) for users without a strong graphics
  card: any OpenAI-compatible service with an API key, OpenRouter
  first. The key lives in the system's password store (Credential
  Manager, Keychain, Secret Service through secret-tool; for the
  session only where there is none), one per server. OpenRouter's
  model list says which models see pictures and what they cost, and the
  settings show both, plus a notice that kits leave the house for an
  address on the internet. A question the service refuses because of
  `temperature`, `reasoning_effort` or `max_tokens` is asked again
  without it (or as `max_completion_tokens`). Measured through
  OpenRouter on the 30-kit sample: Claude Sonnet 5.5 29 factions, 27
  unit types, 22 proxies right in 167 s; gemma-4-31b 26, 23 and 22 in
  258 s. A service on the internet gets four kits at once (one for a
  server nearby, whose graphics card answers one question at a time);
  "too many requests" waits as the service asks, up to five times,
  before the kit counts as failed. Open: a cost estimate before a run.
- **Prompt versions:** each answer records `EnrichmentPrompt.Version`;
  older answers get the status "Older answer", so they can be found and
  described again.
- **Built-in AI** for users without Ollama (decided: llama.cpp's server
  started by SprueGoblin, not LLamaSharp in the process, so a crash or a
  full graphics card ends the server and not the app). Settings › AI
  offers it next to an own server: the card it would run on, the
  download (llama.cpp b12868 with CUDA or Vulkan, gemma 4 12B Q4_0 with
  its vision part and draft heads from ggml-org, about 8 GB, pinned
  with SHA-256), progress, removal. The server listens on 127.0.0.1
  with a new key per start and stops after five idle minutes and with
  the app. Measured on the RTX 2080 Ti, 30 kits: 225 s against
  Ollama's 290 s, faction and unit type level with Ollama; about 8.6
  GB on the card, peak 10.1 GB with the desktop. Only Windows builds
  are pinned; Linux and macOS point to Ollama.
- **Prompt tuning** on a 30-kit sample (all Cinder, from the maintainer's
  library): runs are deterministic, every change flips 3 to 6 kits, so
  a change is kept only when it fixes a whole kind of mistake. Kept:
  the faction list in the schema only, a proxy that names a faction is
  dropped, short names (HB, CL …) named only for kits whose title uses
  them, and the unit type taken from a table when the proxy is a
  well-known data sheet (prompt wording for unit types reached its
  limit: each of five tries broke as much as it fixed). With gemma4:12b
  on the sample: factions 26 of 30 plus one half, unit types 27,
  proxies 20 right and 4 close. Open: pictures that show something
  else than the kit, kits of other armies sorted into a Cinder folder,
  and proxies the model gets wrong.

The rest applies to both providers; costs and the Batch API only to
Claude, and a local run shows the expected time instead of a price.

- **One request per kit:** the title, the folder path, the file list with
  the roles guessed in step 1, the README and license text, and pictures:
  contact sheets of the main parts plus up to three pictures that came
  with the kit. Only names and pictures are sent, never model files. Kits
  with hundreds of parts are split into several requests that share the
  kit's context.
- **Answer as structured output** (`OutputConfig.Format` with a JSON
  schema). For the kit: faction, unit type, which official unit it stands
  in for, description, tags, a not-safe-for-work flag, confidence. For
  each part: role and a short description.
- **Model:** `claude-opus-5-5` by default, changeable in the settings.
- **Batch API** for whole-library runs (half price, results later);
  direct calls for "enrich this kit now".
- **Money:** a dry run counts tokens and shows an estimate first, a
  spending cap is a setting, and no run against a real library starts
  without the maintainer's go-ahead. The current guess for the whole
  library is 10 to 25 US dollars at full price with Opus 5.5 and about
  half through the Batch API; it is a guess until the dry run exists.
- **Refusals and errors** leave the kit as it was, marked for another try.
  Follow the `claude-api` skill on refusal fallbacks and on which errors
  to retry (`resilience` skill for the retries).
- **API key:** `ANTHROPIC_API_KEY` first; otherwise entered in the
  settings and kept by a per-system secret store behind an interface.
- Results are stored by fingerprint, so moved files are not paid for
  twice, and anything the user edited wins over the model's answer.

Done when: a sample of ten kits has been enriched and the maintainer has
looked at the results, before the whole library runs.

## Step 5 — Extras, as wanted

Turntable preview (8 to 16 pre-rendered angles to scrub through), browsing
inside ZIPs, a duplicate report, favourites, a "printed" log, German
texts, an installer with auto-update (Velopack).

Browsing inside ZIPs is done. A ZIP in a kit folder adds its models and
pictures to that kit; a ZIP lying loose in a collection is a kit of its
own. Entries are read in place as streams (classification, fingerprint,
preview, pictures for the AI) and unpacked only for the slicer, into
`archive-cache` in the app data folder. Left out: 3MF files and ZIPs
inside a ZIP. The cache is never emptied yet.

## Step 6 — Reporting problems (done)

Users report problems as GitHub issues, and an app without telemetry
learns only what the issue says. Three parts, in this order:

- **App log:** `logs/SprueGoblin.log` in the data folder; after 1 MB a
  new file starts and one older file is kept. Each start writes the
  version, the system, the graphics card and the chosen AI. After that it
  records:
  - crashes with their stack trace (Native AOT keeps the method names);
  - a summary of every scan;
  - failures of the built-in AI's server, with the server's last lines;
  - one line for each kit the AI describes: how long it took, and
    whether it worked or what went wrong.

  The log stays on the computer and is never sent.
- **Report a problem:** a button in the settings opens a new GitHub
  issue with the version, system, graphics card and AI provider filled
  in. Another button opens the log folder. Issue templates for bugs and
  for wrong AI answers.
- **The AI's question and answer per kit:** the catalog keeps the last
  question (its text, plus the pictures' names and sizes) and the raw
  answer, with model and prompt version, next to the kit's answer. The
  kit page shows them with a Copy button, so the same question can be
  asked again exactly. This needs its own change to the catalog's
  schema.

State on 2026-12-01: the app log is done. A crash in the AOT build
leaves its stack trace in the log, method names included, and a missing
"Exit" entry after a "Start" shows that a session ended in a crash, a
hang or the task manager. Entries are in English in every language.
The report button is done too: Settings › General › Report a problem
opens the bug form (`.github/ISSUE_TEMPLATE/bug.yml`) with version,
system, graphics card and AI filled in from the link's query. An own
server is named by its model only, since its address may be a computer
in the user's network. A "Detailed log" switch on the same card adds
DEBUG entries: the built-in server's start command and its last lines
while loading, each question to the model (the pictures by caption and
size), and its reply with the answer laid out and the token counts and
times. The file may then grow to 8 MB. This covers much of the third
part for whoever reproduces a problem. The catalog copy is still worth
having for a wrong answer that is noticed only later.

Done on 2026-12-01 with the third part: the catalog (schema 9) keeps
each answer's question and the model's answer as it came, by the kit's
content like the answer itself. The kit page shows them folded away
under "What the AI was asked", with a Copy button that hands the text
over for good, so it survives SprueGoblin closing. The issue form for
wrong answers asks for that text. Answers from before have no question
and show no such section.

The log and the AI's questions hold folder names, kit titles and the
answer guide. So nothing is sent by itself, the issue templates and the
Copy button ask users to look the text over before posting it, and the
privacy page says what the log holds. A hang leaves nothing in the log.
A watchdog that notes when the window stopped responding is a later
option.

Done when:
- a crash, a scan and a failed start of the AI server each leave a
  readable entry in the log;
- the report button opens a filled-in issue;
- a kit's question and answer can be copied from its page.

## Open questions for the maintainer

- **Model and budget** for step 4: Opus 5.5 is the default above. Haiku
  5.5 would cost well under a dollar but will know fewer obscure proxies.
  The local model runs first; decide after comparing the ten-kit sample.
- **GitHub:** the CI workflow has never run. It needs the repository
  pushed, which waits for the maintainer's go-ahead.
