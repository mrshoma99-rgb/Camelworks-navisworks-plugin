# Scene Kit

Specification for the appearance and viewpoint module. The screens are drawn
against this file; where the two disagree, correct this file first.

Mockup: https://claude.ai/artifact/Pu5E4t5jVBU4txFgabhYBG

## Purpose

Navisworks can override an element's colour and transparency and hide it, but
records none of it: no list, no names, no order, no per-view storage, and no
undo short of a global reset. The current overrides cannot be read back without
clearing them.

Scene Kit supplies that record: an ordered stack of named appearance layers,
stored per viewpoint and applied on request. This is the per-view graphics
behaviour Revit provides and Navisworks does not.

## Features

1. Hold a stack: named layers for the current scene, in order, each with a
   target and a rule. Later layers take precedence.
2. Enable and disable layers without deleting them.
3. Group layers under a name, and enable or disable a group at once.
4. Read the overrides already in the model, reported at the tree level where
   each was applied.
5. Adopt a reported override into an editable layer.
6. Apply the stack, writing only the differences.
7. Store one stack per scene — each saved viewpoint plus the default 3D view —
   in the project file.
8. Copy a stack between scenes, appending or replacing, with grouping.
9. Follow the current viewpoint, or not, per a setting.
10. List overrides in the model that no layer accounts for.

## Implementation

The engines are in `CamelWorks.Core/Appearance/` and are retained. This rebuild
is of the UI.

| Feature | Engine | Notes |
| --- | --- | --- |
| 1, 2 | `AppearanceLayer`, `LayerTarget` | `Visible`/`Colour`/`Transparency` are each `null` for "decides nothing". `IsEnabled` is the layer's own on/off. |
| 1 | `AppearanceStack.Fold(layers, resolver)` | Resolves every target and folds the stack to one appearance per element. |
| 3 | `AppearanceLayer.Group` | A shared name; see below. |
| 4 | `AppearanceOrigins`, `OriginScan` | A stateful fold fed `Enter`/`Exit` down a walk. Holds frames for the current path only, so memory is O(depth). |
| 4 | `SceneCache` | One reading per scene, discarded on apply. |
| 6 | `AppearancePlanner.Plan(fold, current)` | Takes the current state and batches only the differences. |
| 7, 8 | `StackLibrary` | `KeyFor(viewId)`, `Read`, `Write`, `Scenes`, `Copy`. `Copy` mints fresh ids so an edited copy does not affect the original. |

### Grouping

`AppearanceLayer.Group` is a nullable name. The stack stays one flat ordered
list, because order determines which layer wins and a tree would make the
relative order of two layers depend on which branch they were read from. The
panel blocks consecutive runs of the same group for display, so a group
occurring twice in the stack displays twice. Disabling a group disables its
layers. One level only.

Group is written only when set, so a stack with no grouping serialises as it
did before the field existed. A blank group folds to null on read.

### Target kinds

Navisworks distinguishes a selection set (a fixed list) from a search set (a
stored search, re-run on use). Scene Kit uses those terms.

| Panel option | `LayerTarget` | Resolved |
| --- | --- | --- |
| Current selection | `Elements(keys)` | Once, when the layer is created. |
| Navisworks set | `Set(SetExpression.InSet(id))` | As the host keeps that set: a search set re-runs on every apply, a selection set is a fixed list. |
| Search | `Set(SetExpression.Where(...))` | Every apply. |

Re-resolution is a property of the target, not a setting, so there is no
live/frozen toggle. The panel offers one action, Freeze, which resolves the
target and stores the result as a fixed list; `LayerTarget.ReResolves`
determines whether it is offered.

### Host constraints

Overrides are document state: one appearance, shared by every view. Per-scene
stacks are Scene Kit's record, not host state.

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

### Entry path

The tab opens on the stack. A stack is a small saved document and needs no
model access to display. Reading the model is a separate action with a scope,
progress reporting and cancellation.

The v0.18.0 tab opened by walking the federation. That did not complete, which
left the rest of the module unreachable.

The saved-viewpoint source reads only the items a viewpoint names, and is the
default.

### Anatomy

`CAMELWORKS_DESIGN.md` §3b, bench split: two related tables, verbs in the pane
headers, one action row. The v0.18.0 tab used §3 run-and-configure with an
options rail, which does not fit a surface items are moved between.

### Screens

- **Appearance** — layers left, residue right. Layer rows: enable, swatch, name
  over target, count covered, rule. Pane-header verbs act on the selected
  rows: move up, move down, group, edit, copy to scene, delete. Residue rows:
  where it was applied, kind, count beneath. Residue verbs: select in model,
  create layer, reset. Action row: Apply, then the layer and item counts, then
  the two settings that change what Apply does.
- **One layer** — name and group; target, as one of the three kinds above, with
  the chosen set's kind shown; whether it re-runs, and Freeze; colour,
  transparency and hide.
- **Read overrides** — source (saved viewpoint, or current model state with a
  scope), progress with counts and cancellation, and the cached readings with
  their ages.
- **Scenes** — each scene with its layer count and last apply; copy between
  scenes, appending or replacing; behaviour on viewpoint change.

### Design system

BIMCamel supplies colour, type, radii, spacing, icons and content voice. Its
`brand-blue` is `#2563eb`, the same value as the plug-in's `Accent`, and its
`ink-*` tokens are specified for panels over a 3D viewer. The plug-in keeps its
own anatomy, density and dark theme; BIMCamel defines light only.

## Out of scope

`AppearanceTransfer` (`Capture`, `TransferOptions`, `TransferMatch`) copies
overrides from one model to another by re-matching elements. It has no UI
surface anywhere. It belongs on its own screen.

## Acceptance

In order:

1. The tab opens on a federation and shows the stack, with no model scan on the
   path. Includes the empty-stack case.
2. Reading a saved viewpoint completes, and its count matches the host's Saved
   Viewpoint dialogue.
3. Reading the model with a small scope completes, reports progress, and
   cancels on request.
4. Reading everything completes, or is bounded by scope. The v0.18.0 freeze is
   not yet explained. Current hypothesis: the scan derives "carries something"
   from `!Same(geometry.PermanentColor, geometry.OriginalColor)`; if ordinary
   materials make those differ, most elements classify as overridden and a key
   is built per element. One instrumented run, logging elapsed time and the
   classified count, settles it.
5. Apply writes only the differences, verified against host state.
6. A stack survives save and reopen with its grouping, and copies to another
   scene with it.
7. A project written before grouping opens unchanged, and one with no grouping
   is written back unchanged.

Steps 1 to 3 are the release bar. Step 4 can ship as a scope limit.
