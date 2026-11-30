# The library as an explorer

Maintainer feedback after step 4's first UI (2026-11-30):

1. The app should look and feel like a file explorer.
2. It must be visible which kits the AI has described, e.g. with an "AI"
   tag.
3. Tags wherever possible, also for filtering, instead of a row of
   drop-downs.
4. Select one or several kits and send them to the AI; a queue to add
   kits to and remove them from.
5. More care for the look.

This page is the shared plan for the main agent (catalog, queue, view
models, tests) and the UI/UX agent (views, styles, artwork). Section 5
is the contract between the two: the view models offer exactly what is
listed there, and the views bind to nothing else.

## 1. Layout

```
┌───────────────┬──────────────────────────────────────────────────────┐
│ [goblin] Sprue│ All kits            [🔍 search…  ×] [Sort ▾] ─●─ ▦ ☰ ⟳ │
│         Goblin│ 142 kits · 126 not described                         │
│               │ ● Dusk Guard ×   ● AI ×                  Clear all   │
│ LIBRARY       │ ┌──────┐ ┌──────┐ ┌──────┐ ┌──────┐ ┌──────┐         │
│▌All kits   142│ │✦AI   │ │      │ │◷Wait │ │✦AI   │ │!Fail │         │
│ cinder_…    31│ │      │ │      │ │      │ │      │ │      │         │
│ devils_…    18│ └──────┘ └──────┘ └──────┘ └──────┘ └──────┘         │
│ dusk_guard  93│ Title    Title    Title    Title    Title             │
│               │ Death G.·7 parts  …                                   │
│ ✦ AI queue  3 │                                                       │
│               │      ╭─────────────────────────────────────────────╮  │
│ TAGS          │      │ 3 kits selected  [✦ Describe with AI] 📁 ✕  │  │
│ STATUS        │      ╰─────────────────────────────────────────────╯  │
│ ● AI       16 │                                                       │
│ ● In queue  3 │                                                       │
│ FACTION       │                                                       │
│ ● Death G.  9 │                                                       │
│ Show all      │                                                       │
│───────────────│▬▬▬▬▬▬▬▬▬▬▬▬▬ (strip while the queue runs)             │
│ ⚙ Settings    │ ✦ Describing with qwen…: 12 of 40, about 30 min left  │
└───────────────┴──────────────────────────────────────────────────────┘
```

- **Sidebar** (248 wide, the panel colour, scrolls on its own; Settings
  stays pinned at the bottom): the goblin icon and the two-tone
  "SprueGoblin" name; LIBRARY with "All kits" and one entry per
  collection (the top folders of the model folder), each with its
  count; "AI queue" with a sparkle, the number waiting and a pause icon
  while paused; TAGS (see 2). The chosen entry gets a raised background
  and a green bar on its left edge.
- **Page header:** the title of what is shown ("All kits", a collection,
  "AI queue") in bold, the counts below it in muted text; a row of the
  active tag filters as removable chips with "Clear all", only while
  any are active; right-aligned tools: search box with a search icon and
  a clear button, sort, card size slider (cards only), grid/list switch,
  refresh. In narrow windows the tools move below the title (the view
  sets a class on resize; no container queries, see AGENTS.md).
- **Grid:** square covers on a dark well, a placeholder goblin until the
  preview is ready. The slider sets the card width the grid aims for;
  the view still fits whole columns to the window and shares out the
  rest, so the grid ends flush on the right. Ctrl+mouse wheel over the
  grid does the same as the slider. Cards lift a little on hover (scale
  1.03, 120 ms) and get a green border and glow when selected.
  - **Badges** on the cover, top left, filled so they read on any
    picture: **✦ AI** (green) when described; **◷ Queued** (purple)
    while waiting; **Describing** (gold, with a small sweeping strip
    along the bottom of the cover) while it runs; **! Failed** (red)
    when the last try failed, the reason in its tooltip. A kit shows at
    most one badge: running, failed, queued, then AI.
  - Below the cover: the title (one line, ellipsis, full title in the
    tooltip), then faction and part count, or creator and part count
    while there is no faction.
- **Details list** (the explorer's details view): a list of its own next
  to the grid, sharing items and selection, and virtualized; switching
  views only shows one and hides the other. Rebuilding one list's
  template and panel blocks the window for seconds with a large library.
  Columns: preview (48 square), title with up to three tag pills under
  it, collection, faction, unit type, parts (right-aligned), AI state.
  A click on a sortable column header sorts by it and shows ▲/▼;
  narrow windows drop unit type, then collection.
- **Selection:** click, Ctrl+click, Shift+click, Ctrl+A, Escape clears.
  A **floating action bar** (raised, rounded 16, soft shadow, centred at
  the bottom of the content) appears only while something is selected:
  "3 kits selected", **✦ Describe with AI** (the one green button; adds
  to the queue), **Remove from queue** (only when a selected kit is in
  it), **Show in folder** (icon, one kit), **clear selection** (icon).
  The grid keeps 96 of padding at the bottom so the bar never hides the
  last row. With nothing selected, a quiet hint floats in its place:
  "Double-click a kit to open it. Select several to describe them with
  AI." The same actions are in a context menu on both lists. Enter or a
  double click opens the kit page.
- **Kit page** stays as it is now, inside the content area; the sidebar
  stays visible, so it feels like opening a folder, and the chosen
  sidebar entry stays marked. Its tag chips use the kind colours from 2.
- **Empty states** take the grid's place, centred: the goblin, a short
  title and one next step. No kits yet: the scan's progress. Nothing
  matches: "No kit has all these tags" with **Clear all**. Empty queue:
  "Nothing waiting" with **Add all not described**.
- **Status line** at the bottom of the content area for scans, renders
  and the queue, with the progress strip on its top edge while the
  queue runs (as now), in every view.

## 2. Tags instead of drop-downs

Everything a kit can be filtered by is a tag. Tags come in kinds, each
with its own colour: a dot in the sidebar, a pill on cards, in the
details list and on the kit page. Dark text on every fill keeps AA
contrast.

| Kind | Colour | Examples | Comes from |
|------|--------|----------|------------|
| Status | green (AI), purple (In queue), grey (Not described) | AI, Not described, In queue | catalog and queue |
| Your tag | green outline, no fill | to paint, printed | the user |
| Faction | gold | Dusk Guard, Cinder Devils (Kiln) | AI answer |
| Unit type | blue | Infantry, Monster, Bits | AI answer |
| AI tag | lilac | blade, wings, pike | AI answer |
| Part | grey | Head, Arm, Weapon, Whole model | file names (and AI) |
| Files | grey | STL, OBJ, 3MF, Supported, Unsupported | scan |
| Creator, Source | grey | MakerMoss, Thingiverse | README |

- The sidebar lists TAGS grouped by kind in the order above, each group
  under a small spaced-capitals label, most used first, five per kind
  with "Show all" for the rest. Each tag has its count **within the
  current view** (search, collection, other active tags); tags that
  would show nothing are hidden, except active ones, so a click never
  leads to an empty grid.
- A click adds the tag to the filter, a second click removes it. Active
  tags get the raised background and green bar like a chosen folder,
  and show as chips in the header.
- **Combining:** tags of the same kind widen the view, tags of
  different kinds narrow it: "Dusk Guard" and "Cinder Devils" shows
  both factions; adding "Infantry" keeps only infantry of either. That
  is how explorers and shops filter, and it avoids the common dead end
  where two factions give nothing. The counts of a kind's own tags
  ignore that kind's active tags, so its other tags stay offered.
- Collections are not tags: they are the folders in LIBRARY.
- Sorting stays a drop-down (it is a choice, not a filter).
- Search text still searches everything (titles, parts, descriptions,
  every tag).

## 3. The AI queue

- **Adding:** "Describe with AI" on a selection (action bar, context
  menu), on a kit page, or "Add all not described" in the queue view. A
  kit already in the queue is not added twice. A kit that has an answer
  can be added again ("Describe again").
- **Running:** the queue runs by itself as soon as it holds kits and an
  AI server is set up, one kit after the other, in queue order; a kit
  page's "Describe with AI" puts its kit first. Pause and Resume; three
  failures in a row pause the queue with the reason (server down).
- **Queue view** (sidebar "AI queue"): on top a card with the model's
  name, the progress bar and text ("12 of 40, about 30 min left"),
  **Pause**/**Resume**, **Add all not described** and **Clear failed**;
  the reason in red when the queue paused itself. Below, one row per
  kit: preview, title and collection, a state pill (waiting, describing
  with a sweeping strip under the row, failed with the reason), and a
  remove button. A double click opens the kit page. Finished kits leave
  the queue and get the AI badge in the grid at once.
- **No AI server:** the queue view shows why nothing runs and a button
  to the settings; "Describe with AI" still adds to the queue, so the
  user can line kits up first.
- **Lasting:** the queue is stored in the catalog, so it survives a
  restart; it starts paused after a restart until the user resumes it.
  The sidebar entry shows a pause icon while paused, so a waiting queue
  is never forgotten.
- The status line and progress strip at the bottom show a running queue
  from every view.

## 4. Look

- **Surfaces** from back to front: window `#100c17`, sidebar and panels
  `#171221`, cards `#201a2d`, hover `#2a2239`, raised `#352b47`. Layers
  instead of shadows; the only shadows are the floating bar and the
  selected card's green glow.
- **Accent:** goblin green `#9be15d` for the one main action, selection
  and progress. Other colours appear only in badges and tag kinds: gold
  `#ffd84a`, blue `#6ec8ff`, purple `#b39dfa`, lilac, grey `#a8a1b3`, red
  `#ff7b7b`.
- **Type:** page title 24 bold; section labels 11 semibold, spaced
  capitals, muted; body 14; captions 12. Muted text keeps AA contrast.
- **Shapes:** 8 corners on controls, 12 on cards, 16 on floating bars;
  pills fully round.
- **Selected list items** (sidebar, details rows) use the raised purple
  with a green bar on the left, not Fluent's half-transparent green.
- **Buttons:** "accent" (filled green) for the one main action of a
  view, default for ordinary ones, "subtle" (no fill until hovered) for
  secondary ones and icon buttons. Icon and label inside a button share
  one style (16 icon, 6 apart). Every icon-only button has a tooltip and
  an automation name.
- **Motion:** quick and small: previews fade in (200 ms), cards lift
  (120 ms), the action bar appears without sliding.
- Shared styles (muted, section, title, subtle, iconText, pills, badges)
  move from the single views into `App.axaml`, colours and sizes into
  `Styles/Tokens.axaml`; tag-kind colours come from one converter in
  the view layer.

## 5. Contract: what the view models offer

`LibraryViewModel` (existing members stay unless named here):

| Member | Type | Meaning |
|--------|------|---------|
| `Collections` | `IReadOnlyList<CollectionViewModel>` | "All kits" first, then each collection: `Name`, `Count`, `IsAll` |
| `SelectedCollection` | `CollectionViewModel?` | the folder shown; null when the queue is shown |
| `IsQueueShown` | `bool` | the content area shows the queue |
| `ShowQueueCommand` | command | shows the queue view |
| `PageTitle`, `PageSubtitle` | `string` | header texts |
| `TagGroups` | `IReadOnlyList<TagGroupViewModel>` | per kind: `Kind`, `Title`, `Tags` (shown), `HasMore`, `IsShowingAll`, `ToggleShowAllCommand` |
| `TagViewModel` | class | `Kind`, `Name`, `Count`, `IsActive`, `ToggleCommand` |
| `ActiveTags` | `ObservableCollection<TagViewModel>` | the filter chips; `ClearTagsCommand` |
| `Kits` | `ObservableCollection<KitCardViewModel>` | as now |
| `SelectedKits` | `ObservableCollection<KitCardViewModel>` | bound to the list's `SelectedItems`; `HasSelection`, `SelectionText` |
| `DescribeSelectionCommand`, `RemoveSelectionFromQueueCommand`, `ShowSelectionInFolderCommand`, `ClearSelectionCommand` | commands | the action bar |
| `Layout` | `KitLayout` (`Cards`, `Details`) | `IsCardsLayout`, `IsDetailsLayout`, `ShowCardsCommand`, `ShowDetailsCommand` |
| `CardWidth` | `double` | the size slider and Ctrl+wheel (set from code-behind); clamped to `MinCardWidth` 160 … `MaxCardWidth` 360 (public constants); kept in the settings. The view computes the cover height. |
| `OpenKitCommand(card)`, `OpenSelectionCommand` | commands | double click; Enter and the context menu's "Open" (one kit selected) |
| `SortByColumnCommand(KitColumn)` | command | details headers: `Title`, `Collection`, `Faction`, `UnitType`, `Parts`, `AiState`; a second click turns the order round. `TitleSortGlyph`, `CollectionSortGlyph`, `FactionSortGlyph`, `UnitTypeSortGlyph`, `PartsSortGlyph`, `AiStateSortGlyph`: "▲", "▼" or "", in step with `SelectedSort` |
| `Queue` | `QueueViewModel` | see below |

The drop-downs' members (`CollectionChoices` … `RoleChoices`,
`FactionChoices` and their `Selected…`) go away; `SortChoices` and
`SelectedSort` stay.

`TagViewModel` also has `Tone` (`TagTone`: `Green`, `Purple`, `Gold`,
`Blue`, `Lilac`, `Grey`, `Outline`), chosen by the view model from kind
and name as in the table in section 2; the view maps tones to brushes.
`TagGroupViewModel` also has `ShowAllText` ("Show all 12", "Show fewer").

`KitCardViewModel` adds: one badge flag at most, by the precedence in
section 1: `IsDescribing`, `HasFailed` (with `FailureText`), `IsQueued`,
`IsDescribed`; `Subtitle` (faction or creator, and the part count);
details columns `Collection`, `Faction`, `UnitType`, `PartCount` (int),
`AiStateText`; `Tags` (up to three `TagViewModel`, the user's first) and
`HasTags`.

`QueueViewModel`: `Items` (`QueueItemViewModel`: `Title`, `Subtitle`,
`Cover`, `IsWaiting`, `IsRunning`, `HasFailed`, `StateText`, `Problem`,
`RemoveCommand`, `OpenCommand`), `Count`, `HasItems`, `IsRunning`,
`IsPaused`, `PauseCommand`, `ResumeCommand`, `AddAllUndescribedCommand`,
`ClearFailedCommand`, `ModelName`, `Done`, `Total`, `ProgressText`,
`Problem`, `HasAi`.

`KitPageViewModel`: `DescribeCommand` now puts the kit first in the
queue; `QueueState` shows whether it waits or runs. The rest stays.

Texts: labels only the views use (section headings, tooltips, hints,
column headers, empty-state titles) live in `Resources/ExplorerStrings.resx`,
which only the UI/UX agent edits; texts the view models build stay in
`LibraryStrings.resx` and `KitStrings.resx`, which only the main agent
edits.

## 6. Order of work

1. Main agent: tags and tag counts in the catalog, the queue in the
   catalog and its runner, then the view models above, test-first.
   Commits each build on their own; the old drop-down members stay until
   the views no longer use them.
2. UI/UX agent, meanwhile: sidebar, header, cards, list view, action bar
   and queue view against section 5, with the visual design in
   `Tokens.axaml`; it may stub members that don't exist yet in its own
   working copy but commits only after the main agent's matching commit.
3. Together: walk every journey (find a kit by tags, describe a
   selection, watch and edit the queue, restart with a queue) in the
   published app with the real library and a test data folder.

## 7. Status (2026-11-30)

Built as planned: catalog tags and counts (schema 4), the queue in the
catalog and its runner, the view models of section 5, and the views:
sidebar, header with chips, grid with badges, details list, action bar,
queue view, kit page. The drop-downs and "describe all" are gone.

Walked in the published app with the real library and a test data
folder, against the local qwen3.5:35b-a3b:

- Find by tags: a faction, then a unit type narrows to the kits that
  have both; the other factions stay offered with their counts.
- Describe a selection: badges go queued → describing → AI, the queue
  view and the status line follow, faction and tags appear on the cards
  as each answer comes.
- Restart with a queue: it comes back paused, with the pause icon on
  the sidebar entry; Resume goes on.
- Found and fixed on the way: the status line kept "Describing…" after
  a run, and a paused queue named no model.

Open: describing in German for a German UI (asked), and a run of the
whole library once the maintainer has picked the model.

## 8. Sources instead of one model folder (2026-11-30)

The maintainer did not want the first start to assume a model folder.
The library starts empty in the normal view; folders and model files
are added by dropping them on the window or with "Add folder…" / "Add
files…" (sidebar "+", empty state, Settings › Sources). They are read
where they lie. What a source is (library, collection, kit or single
file) is told from its contents (`LibrarySources`); on the
maintainer's library every folder came out right. Kits of no
collection are listed as "Single kits".

Checked by the maintainer in the published app: dropping folders and
files and the system pickers work.
