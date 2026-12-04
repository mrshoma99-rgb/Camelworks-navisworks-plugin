# View Manager

Specification for the appearance and viewpoint module. The screens are drawn
against this file; where the two disagree, correct this file first.

Mockup: https://claude.ai/artifact/Pu5E4t5jVBU4txFgabhYBG

## Purpose

Navisworks can override an element's colour and transparency and hide it, but
records none of it: no list, no names, no order, no per-view storage, and no
undo short of a global reset. The current overrides cannot be read back without
clearing them.

View Manager gives each viewpoint a list of named appearance layers, stored in the
project file and applied on request. This is the per-view graphics behaviour
Revit provides and Navisworks does not.

## Features

1. List the viewpoints, in their folders, with how many layers each has. The
   default 3D view is one of them.
2. Show and edit the layers of the selected viewpoint: ordered, named, each
   with a target and a rule. Later layers take precedence.
3. Enable and disable layers without deleting them.
4. Group layers under a name, and enable or disable a group at once.
5. Target a layer at the current selection, at one or more Navisworks sets
   (selection or search, mixed), or at a search typed into the layer.
6. Fill a viewpoint's layers four ways: add one by hand, scan the viewpoint,
   copy from another viewpoint, or import a file.
7. Scan a viewpoint for the overrides already in the model, reported at the
   tree level where each was applied, and add the ticked ones as layers.
8. Apply the selected viewpoint's layers, writing only the differences.
9. Store each viewpoint's layers in the project file.
10. Copy layers between viewpoints, appending or replacing.
11. Export and import a viewpoint's layers as a file.
12. Follow the current viewpoint, or not, per a setting.

## Implementation

The engines are in `CamelWorks.Core/Appearance/` and are retained. This rebuild
is of the UI.

| Feature | Engine | Notes |
| --- | --- | --- |
| 2, 3 | `AppearanceLayer`, `LayerTarget` | `Visible`/`Colour`/`Transparency` are each `null` for "decides nothing". `IsEnabled` is the layer's own on/off. |
| 2 | `AppearanceStack.Fold(layers, resolver)` | Resolves every target and folds the list to one appearance per element. |
| 4 | `AppearanceLayer.Group` | A shared name; see below. |
| 5 | `SetExpression.Or` over `InSet` | Several sets in one layer. Already supported; the UI did not expose it. |
| 7 | `AppearanceOrigins`, `OriginScan` | A stateful fold fed `Enter`/`Exit` down a walk. Holds frames for the current path only, so memory is O(depth). |
| 7 | `SceneCache` | One reading per viewpoint, discarded on apply. |
| 8 | `AppearancePlanner.Plan(fold, current)` | Takes the current state and batches only the differences. |
| 1, 9, 10 | `StackLibrary` | `KeyFor(viewId)`, `Read`, `Write`, `Scenes`, `Copy`. `Copy` mints fresh ids so an edited copy does not affect the original. |
| 11 | `LayerStackJson` | Already writes and reads a layer list as JSON. Export and import need file handling and a version header on top of it. |

### Not yet in the engines

- **Export and import a file.** `LayerStackJson` does the serialising; what is
  missing is reading and writing the file, and a version header so a file from
  a later build is refused rather than half-read.
- **"Everything visible" as a target.** There is no visibility-based
  `SetCondition`, and `SetExpression.Everything` does not exclude hidden items.
  It needs either a host query for visible items or `Everything` minus the
  items currently hidden.

### Grouping

`AppearanceLayer.Group` is a nullable name. The list stays flat and ordered,
because order determines which layer wins and a tree would make the relative
order of two layers depend on which branch they were read from. The panel
blocks consecutive runs of the same group for display, so a group occurring
twice in the list displays twice. Disabling a group disables its layers. One
level only.

Group is written only when set, so a viewpoint with no grouping serialises as it
did before the field existed. A blank group folds to null on read.

### Target kinds

Navisworks distinguishes a selection set (a fixed list) from a search set (a
stored search, re-run on use). View Manager uses those terms, and the set list
shows each set's kind.

| Panel option | `LayerTarget` | Resolved |
| --- | --- | --- |
| What is selected now | `Elements(keys)` | Once, when the layer is created. |
| Sets, one or more | `Set(InSet(a))`, or `Set(Or(InSet(a), InSet(b), …))` | As the host keeps each set: a search set re-runs on every apply, a selection set is a fixed list. |
| A search of my own | `Set(Where(...))` | Every apply. |

Re-resolution is a property of the target, not a setting, so there is no
live/frozen toggle.

### Host constraints

Overrides are document state: one appearance, shared by every view. Per-viewpoint
layers are View Manager's record, not host state.

The two kinds of override are recorded differently:

- Hiding is recorded on the item passed to `SetHidden` and inherited by
  descendants without marking them, so a leaf inside a hidden storey reports
  `IsHidden == false`.
- Colour and transparency are stored on geometry. Applying to a parent writes
  the value to every leaf, and the level it was applied at is not recorded.

A model walk therefore reports the applied level exactly for hiding and can
only infer it for colour. A saved viewpoint records both exactly, in
`GetVisibilityOverrides().Hidden` and
`GetAppearanceOverrides().MaterialOverrides`, both readable without applying
the viewpoint.

## UI

### Shape

One screen, master and detail. The left panel lists the viewpoints; the right
shows the layers of the selected one, and every action in the right panel acts
on that viewpoint.

A viewpoint is the unit the user works in, so it is the thing being selected.
The word "stack" does not appear anywhere in the UI; `StackLibrary` is an engine
name only.

An earlier draft split the screen into the layer list and a second list of
overrides that no layer accounted for. Both panels held layer-shaped rows with
no relationship between them, which did not say what the user was looking at.
Unaccounted overrides are a scan result, so they are now a one-line notice on
the viewpoint that has them, with Scan as the action.

### Entry path

The screen opens on the viewpoint list and the selected viewpoint's layers,
with no model access. Scanning is a separate action with a source, a scope,
progress reporting and cancellation.

The v0.18.0 tab opened by walking the federation. That did not complete, which
left the rest of the module unreachable. Reading a viewpoint's own record is the
default source because it touches only the items that viewpoint names.

### Filling a viewpoint's layers

Four routes, in the right panel's action row:

- **Add layer**, for one by hand.
- **Scan this viewpoint**, which lists the overrides already in the model and
  adds the ticked ones as layers, one per location.
- **Copy from another viewpoint**, a viewpoint picker plus which of its layers
  to take, appending or replacing.
- **Import**, from a file written by Export.

### Screens

- **Viewpoints and their layers** — viewpoints left, in folders, each with its
  layer count and a marker on the one open in Navisworks. Layers right, with
  enable, swatch, name over target, count covered and the rule in words;
  pane-header verbs for move up, move down, group, edit and delete; the four
  Add routes beneath; a notice when the viewpoint has overrides no layer
  accounts for. Action row: Apply to the model, the layer and item counts,
  Explain result, Export. The empty case names the four routes.
- **Add or edit a layer** — name and group; then one target from the three
  kinds, with the set list filterable by text and by kind and multi-select, and
  a running count of what is covered; then colour, transparency and hide.
- **Scan a viewpoint** — source, progress with counts and cancellation, then
  what was found with a tick per row and All/None, and the count of layers that
  Add will create.
- **Copy layers** — the source viewpoint on the left (the target is disabled in
  that list), its layers on the right with ticks, and append or replace.

### Design system

BIMCamel supplies colour, type, radii, spacing, icons and content voice. Its
`brand-blue` is `#2563eb`, the same value as the plug-in's `Accent`, and its
`ink-*` tokens are specified for panels over a 3D viewer. The plug-in keeps its
own anatomy, density and dark theme; BIMCamel defines light only.

Every option row and every labelled field sits on a shared grid, so the
control, the label and the trailing count line up down the panel.

## Carried over or not

`AppearanceTransfer` (`Capture`, `Match`, `Layers`) copies overrides from one
model to another by re-matching elements, and produces layers from the match.
It already has a surface: the Travel panel in the existing
`SetsViews.AppearanceScreen` captures a snapshot, matches it against the open
model and adds the result as layers.

It is a different job from editing one viewpoint's layers, so the rebuilt
screens leave it out and it needs its own. Until that screen exists, removing
the old panel would remove working functionality, so it stays where it is.

## Acceptance

In order:

1. The screen opens on a federation, lists the viewpoints, and shows the
   selected one's layers, with no model scan on the path. Includes a viewpoint
   with no layers.
2. Scanning a viewpoint's own record completes, and its count matches the
   host's Saved Viewpoint dialogue.
3. Scanning the model with a small scope completes, reports progress, and
   cancels on request.
4. Scanning the whole model completes, or is bounded by scope. The v0.18.0
   freeze is not yet explained. Current hypothesis: the scan derives "carries
   something" from `!Same(geometry.PermanentColor, geometry.OriginalColor)`; if
   ordinary materials make those differ, most elements classify as overridden
   and a key is built per element. One instrumented run, logging elapsed time
   and the classified count, settles it.
5. Apply writes only the differences, verified against host state.
6. A layer targeting two search sets covers the union of both.
7. A viewpoint's layers survive save and reopen with their grouping, and copy
   to another viewpoint with it.
8. A project written before grouping opens unchanged, and one with no grouping
   is written back unchanged.

Steps 1 to 3 are the release bar. Step 4 can ship as a scope limit.
