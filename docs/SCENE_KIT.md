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
3. **Group layers** under a name — "Structure", "MEP", "Clash review" — so a
   panel of forty stays readable and a whole group turns off at once.
4. **Read what is already in the model** and report it at the level in the
   tree where it was applied, so a storey that was hidden is one line and not
   884.
5. **Adopt** anything it read into a layer you can then edit.
6. **Apply** the stack, writing only what has to change.
7. **Keep one stack per scene** — every saved viewpoint, plus the plain 3D
   view — in the project file beside the model.
8. **Copy a stack between scenes**, adding to or replacing what is there,
   grouping and all.
9. **Follow you** when you move between viewpoints, or not, as you prefer.
10. **Show the residue**: overrides in the model that no layer in the stack
    accounts for.

## How each one works

The engines are in `CamelWorks.Core/Appearance/`. They are tested and they
are kept; this rebuild is of the UI.

| Feature | Engine | Notes |
| --- | --- | --- |
| 1, 2 | `AppearanceLayer`, `LayerTarget` | `Visible`/`Colour`/`Transparency` are each `null` for "say nothing". `IsEnabled` is the layer's own on/off. |
| 1 | `AppearanceStack.Fold(layers, resolver)` | Resolves every target and folds the stack to one appearance per element. |
| 3 | `AppearanceLayer.Group` | A name layers share, not a container — see below. |
| 4 | `AppearanceOrigins`, `OriginScan` | A stateful fold fed `Enter`/`Exit` down a walk; holds frames for the current path only, so it is O(depth) in memory. |
| 4 | `SceneCache` | Keeps a reading per scene. Dropped on apply, because the scene is then no longer the one that was read. |
| 6 | `AppearancePlanner.Plan(fold, current)` | Takes the current state and batches only the differences. |
| 7, 8 | `StackLibrary` | `KeyFor(viewId)`, `Read`, `Write`, `Scenes`, `Copy` — `Copy` mints fresh ids so an edited copy leaves the original alone. |

### A group is a label, not a container

`AppearanceLayer.Group` is a nullable name, and the stack stays one flat
ordered list. That is deliberate: the order is what decides which layer wins,
and a tree would let two layers be both above and below one another depending
on which branch you read it from. So the panel blocks consecutive runs of the
same group for display, and a group that appears twice in the stack shows
twice — because a panel that gathered them would imply an order the stack
does not have.

Turning a group off turns its layers off. One level deep, because "Structure",
"MEP", "Clash review" is what people build.

### The three kinds of target

Navisworks already distinguishes a **selection set** (a fixed list of items)
from a **search set** (a stored search that re-runs). Scene Kit uses its
words, and does not invent a fourth concept:

| In the panel | `LayerTarget` | When it is resolved |
| --- | --- | --- |
| The elements I have selected | `Elements(keys)` | Once, when the layer is made. |
| A set from Navisworks | `Set(SetExpression.InSet(id))` | However the host keeps that set: a search set re-runs on every apply, a selection set is a fixed list. |
| A search of my own | `Set(SetExpression.Where(...))` | Every apply. |

So whether a layer re-resolves is a property of what it points at, not a
switch to be flipped — which is why there is no live/frozen toggle. What
there is instead is one action, **Freeze it**, which resolves the target now
and keeps the result as a fixed list. That is the escape hatch for a search
that has become slow on a growing federation, and `LayerTarget.ReResolves`
is how the panel knows whether to offer it.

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

**One layer** — name and group; what it covers, as one of the three kinds
above, with the chosen set's kind shown so the cost is not a surprise; then
whether it re-runs and the **Freeze it** action; then colour, see-through,
and hide what it covers.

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
6. **A stack survives a save and reopen** with its grouping, and copies to
   another scene with it.
7. **A project written before grouping existed opens unchanged**, and one
   nobody grouped is written back byte-for-byte as it was.

Steps 1 to 3 are the release bar. Step 4 can ship as a scope limit.
