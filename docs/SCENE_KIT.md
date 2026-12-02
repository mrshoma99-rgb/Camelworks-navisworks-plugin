# Scene Kit

Rebuilt from the features up. This is the contract the screens are drawn
against and the code is written against; where the two disagree, this file
is wrong and should be corrected first.

Mockup of the screens: https://claude.ai/artifact/Pu5E4t5jVBU4txFgabhYBG

## What it is for

Navisworks lets you override an element's colour and transparency and hide
it, but it keeps no record of what you did. There is no list, no names, no
order, no undo beyond a global reset, and nothing is stored per view. Once a
federation has been marked up by three people over two weeks, nobody can say
what any of it means or take any of it back.

Revit has had the answer for twenty years: per-view graphics overrides, as a
list you can read and edit. Scene Kit is that list for Navisworks — a stack
of named appearance layers, ordered, stored per viewpoint, applied when you
say so.

## What it should do

1. **Hold a stack.** Named layers for the current scene, in order, each with
   a target and a rule. Later layers win.
2. **Turn layers on and off** without deleting them, so a stack can be
   auditioned.
3. **Read what is already in the model** and report it at the level in the
   tree where it was applied, so a storey that was hidden is one line and not
   884.
4. **Adopt** anything it read into a layer you can then edit.
5. **Apply** the stack, writing only what has to change.
6. **Keep one stack per scene** — every saved viewpoint, plus the plain 3D
   view — in the project file beside the model.
7. **Copy a stack between scenes**, adding to or replacing what is there.
8. **Follow you** when you move between viewpoints, or not, as you prefer.
9. **Show the residue**: overrides in the model that no layer in the stack
   accounts for.

## How each one works

The engines are in `CamelWorks.Core/Appearance/`. They are tested and they
are kept; this rebuild is of the UI.

| Feature | Engine | Notes |
| --- | --- | --- |
| 1, 2 | `AppearanceLayer`, `LayerTarget` | `Visible`/`Colour`/`Transparency` are each `null` for "say nothing". `IsEnabled` is the layer's own on/off. |
| 1 | `AppearanceStack.Fold(layers, resolver)` | Resolves every target and folds the stack to one appearance per element. |
| 3 | `AppearanceOrigins`, `OriginScan` | A stateful fold fed `Enter`/`Exit` down a walk; holds frames for the current path only, so it is O(depth) in memory. |
| 3 | `SceneCache` | Keeps a reading per scene. Dropped on apply, because the scene is then no longer the one that was read. |
| 5 | `AppearancePlanner.Plan(fold, current)` | Takes the current state and batches only the differences. |
| 6, 7 | `StackLibrary` | `KeyFor(viewId)`, `Read`, `Write`, `Scenes`, `Copy` — `Copy` mints fresh ids so an edited copy leaves the original alone. |

### Two host facts that the UI has to respect

Overrides are **document** state, not view state — one appearance shared by
every view. Scene Kit's per-scene stacks are our own record, not something
Navisworks keeps.

And the host records the two kinds of override differently:

- **Hiding** is recorded on the item `SetHidden` was given, and inherited by
  everything under it *without marking it*. A leaf inside a hidden storey
  reports `IsHidden == false`.
- **Colour and transparency** are stored on geometry, so applying to a parent
  pushes the value down to every leaf, and the level it was applied at is
  recorded nowhere.

So a walk of the model can report the level for hiding exactly, and can only
**infer** it for colour. A saved viewpoint is better: it keeps its own
`GetVisibilityOverrides().Hidden` and `GetAppearanceOverrides().MaterialOverrides`,
both readable without applying the viewpoint, and both exact.

## How it shows up in the UI

### The one decision that shapes the screen

**Reading the model is not the front door.** The tab that shipped in v0.18.0
opened by walking the whole federation; on a real model it never came back,
so nothing else in the module was ever reachable. But a stack is a small
saved document and costs nothing to show.

So: Scene Kit opens on the stack. Reading is an errand you choose to run,
with a scope, reporting as it goes, stoppable. And the saved-viewpoint path —
which touches only the items that viewpoint names, never the tree — is the
default source.

### Anatomy

`CAMELWORKS_DESIGN.md` §3b, the bench split: this tab is *worked*, not *run*.
Two related tables, verbs as icons in the pane headers, one action row
reading left to right. The tab that shipped used §3 run-and-configure with an
options rail, which is the wrong shape for a thing you move items between.

### The screens

**Appearance** — the bench. Layers left, residue right.
Left pane rows: on/off, swatch, name over target, how many it covers, the
rule in words. Pane-header verbs act on what is picked: up, down, edit, copy
to another scene, remove. Right pane rows: where it was applied, what kind,
how many sit under it; verbs are select in the model, make a layer from it,
put it back. Action row: **Apply the stack**, then how many layers over how
many items, then the two settings that change what applying means.

**One layer** — name; what it covers, as one of what is selected now / a
saved set / anything matching; **Look it up again every time**, which is
`LayerTarget.ReResolves` and the difference between applying in a blink and
searching the federation each time; then colour, see-through, and hide what
it covers.

**Read the scene** — source first (a saved viewpoint, or the model as it
stands now with a scope), then live progress with a real count and a stop,
then the readings it kept with their ages.

**Scenes** — every scene with its layer count and when it was last applied;
copy from one to another, adding on top or replacing; and what happens when
you go to a viewpoint in Navisworks.

### Design-system note

BIMCamel supplies colour, type, radii, spacing, icon discipline and content
voice. Its `brand-blue` is `#2563eb`, already byte-identical to the
plug-in's `Accent`, and its `ink-*` family exists for panels floating over a
live 3D viewer, which is this panel's exact situation. The plug-in keeps its
own desktop anatomy and density, and its own dark theme — BIMCamel is
light-only.

## Not in this module

`AppearanceTransfer` (`Capture`, `TransferOptions`, `TransferMatch`) takes
the overrides off one model and finds the same elements in another. That is
re-applying a markup after a model revision, which is a different job with a
different screen, and it has no surface at all today. It stays out of Scene
Kit rather than being bolted onto the bench.

## How we will know it works

In order, and each one has to pass before the next matters:

1. **The tab opens on a real federation and shows the stack**, with no scan
   on the path. Empty stack included — nothing here needs a template.
2. **Reading a saved viewpoint returns**, and its count matches what
   Navisworks' own Saved Viewpoint dialogue says it overrides.
3. **Reading the model with a small scope returns**, reports as it goes, and
   stops when told to.
4. **Reading everything either returns or is honestly bounded.** The freeze
   is still unexplained. The hypothesis is that the scan decides "carries
   something" from `!Same(geometry.PermanentColor, geometry.OriginalColor)`,
   and that on a real federation ordinary materials make those differ, so
   almost every element reads as overridden, the sparse assumption collapses,
   and a key is built per element. Settling it needs one instrumented run
   logging elapsed time and the count classed as carrying something. If that
   count is near the item count rather than in the hundreds, the hypothesis
   holds and the fix is the classifier, not the walk.
5. **Apply writes, and only what changed**, verified against the host's own
   appearance after.
6. **A stack survives a save and reopen**, and copies to another scene.

Steps 1 to 3 are the release bar. Step 4 can ship as a scope limit.
