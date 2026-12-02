# Current status, read from the code

Written 2026-12-02, from the code at `c9a470e`, after v0.18.0 was installed in Navisworks and the
Scene Kit scan froze.

This is not a plan and not a spec. It answers one question per module: **what stage is it actually
at**, and what is the evidence. Where the answer is "we do not know", it says so.

---

## The one finding that explains everything else

"Does it work" has four possible answers, and this repository has only ever been able to give the
first two.

| | Stage | How it is proven | Coverage |
|---|---|---|---|
| **S1** | The logic is right | `CamelWorks.Core` + tests, on Linux | **2,710 test cases in 145 files** (3,071 counting Theory expansions) |
| **S2** | The host API is used correctly | Compiles for Navisworks 2024, 2025, 2026, 2027 | **All four years, 0 warnings** |
| **S3** | Somebody has looked at the screen | Rendered, by anything | **0 of 51 screens** |
| **S4** | It works on a real model | Run inside Navisworks | **0 modules, until v0.18.0 — which froze** |

S1 and S2 are full. **S3 and S4 are empty.** That is the whole status, and it is why "every check
passes" and "none of it works" are both true statements about this product.

### S3 is emptier than the documents imply

`CAMELWORKS_BUILD_STATE.md` says "Anything visual — **Not verified.** No Navisworks in CI", which is
true but reads as "we could not photograph it". The stronger fact, from the code:

- `CamelWorks.Studio`, the design harness, contains **4 sheets**: "The week, on Project", "Every
  control", "The anatomy", "Empty, wrong, done".
- It references **zero** real view classes. `grep` for `CamelWorks.UI.Views.(Sets|Clash|Coordinate|Data|Compare|Project|Issue)` across `CamelWorks.Studio/*.cs` returns nothing.
- Its 20 panel builders are **hand-written reconstructions**, not the product. `checks/validate-harness.py` holds **23 captions** to a real panel's captions — captions only, not layout.

So the harness is a specimen sheet for the control vocabulary. It is not, and has never been, a
rendering of any screen a user opens. **79,249 lines of `CamelWorks.UI/Views` have never been drawn
by anything.**

### Nothing is unfinished — which is the problem

`grep` for `NotImplementedException`, `TODO`, `FIXME`, `HACK` across `CamelWorks.Core`,
`.Nav`, `.Nav.Clash` and `.UI`: **0 hits.**

There is no half-written code to go and finish. Every screen is wired: `Shell/Apps.cs` declares 11
apps and 51 tabs, and `Views/Surfaces.cs` dispatches all 51 to a real builder. The work that remains
is not writing — it is **validating against a host that nothing here has ever talked to**.

---

## The Scene Kit freeze, and what it tells us

v0.18.0 is the first time any of this ran in Navisworks. The scan froze on the first press. That one
data point falsified an assumption the whole design rested on, and the same *kind* of assumption is
load-bearing in every other module.

**What the scan assumes:** that almost every element is in its untouched state, so building an
`ElementKey` — the expensive act — happens only for the sparse set that carries an override.
`NavViewSession.ScanOrigins` decides "carries something" from
`!Same(geometry.PermanentColor, geometry.OriginalColor)`.

**Leading hypothesis (NOT confirmed — it cannot be, from here):** on a real federation
`OriginalColor` does not equal `PermanentColor` for ordinary materials, so **most elements read as
overridden**. If so the sparse assumption collapses and the code builds a key per element — the
original quadratic cost — on top of a tree walk that now visits every node, not just geometry
leaves. "Stays on scanning forever" is what that looks like.

Two secondary suspects, both real and both cheap to rule out:

1. `Look` calls `AppearanceStack.Fold(_layers, new HostResolver(session))` **before** any progress is
   reported. A layer targeting `SetExpression.Everything` makes that a federation-wide host search
   with no pump — the window would freeze showing "Resolving layers…".
2. `ScanOrigins` reports progress **only for geometry items** (`if (geometry != null) { walked++; … }`).
   Nodes without geometry pump nothing, so a tree-heavy model goes quiet for long stretches.

**What would settle it in one run:** a build that logs, per press, the elapsed time and the count of
elements the scan classed as "carries something". If that count is ~N rather than ~hundreds, the
hypothesis is confirmed and the fix is a hard cap plus a different "is this overridden" test — not
more optimisation of the same assumption.

**Do not take the Scene Kit's S1 evidence as reassurance.** 127 Core test cases pass for it, including
tests asserting the exact roll-up behaviour. They pass against `FakeViewSession`, whose notion of
"overridden" is a dictionary I wrote. The fake agreed with me because I wrote both.

---

## Module by module

Sizes are lines of code; test cases are attributed by test-file name (mapping shown in the appendix
command). Every module is **S1 ✓, S2 ✓, S3 ✗, S4 ✗** — the columns that differ are how much S1
covers and what each one is betting on at S4.

### Clash Manager — the largest, and the most exposed
- **Screens (7):** Create, Manage, Filter, Exchange, Report, Clash matrix, Settings
- **Code:** 15,288 Core · 13,238 `ClashManageViews.cs` + 11,471 `MatrixWindow.cs` + 4,970 `CoordinateViews.cs`
- **Tests:** 1,005 cases — by far the best-covered logic in the product
- **S1 proves:** the rule pipeline, grouping, carry-over with two-pass matching, the New/Persisting/Resolved/Regressed delta, cross-test duplicate collapse, the funnel that accounts for every result, BCF 2.1/3.0 round-trips, the clash matrix from a spreadsheet
- **S4 bets on:** `CamelWorks.Nav.Clash` loading **reflectively**, because `Autodesk.Navisworks.Clash.dll` ships with Manage and not Simulate. That reflection path has never executed. Also needs a licensed Manage seat to test at all
- **Judgement:** the deepest logic and the thinnest proof it reaches a host. Two screens are 24,709 lines nobody has seen

### Model Audit
- **Screens (5):** Health, IDS, Models, Broken Links, Project
- **Code:** 6,637 Core (Checks) + 5,955 (Project) · 1,405 `IdsWindow.cs` + 2,535 `ProjectViews.cs`
- **Tests:** 226 cases
- **S1 proves:** IDS reading, health grading, the model manifest, intake, the project file opening in every failure mode (missing, damaged, unwritable, newer)
- **S4 bets on:** reading real `.ids` files from authoring tools; the store's atomic writes and advisory lease on a real network share
- **Note:** IDS is read-only by design, and its schema is not validated in CI (the proxy blocks w3.org)

### Data Manager
- **Screens (6):** Properties, Write, Excel, External Data, Levels & Zones, Breakdown
- **Code:** 10,842 Core (Data) + 4,026 (Field) · 2,829 `DataViews.cs` + 912 `DataLinkWindow.cs`
- **Tests:** 215 cases
- **S1 proves:** formulas, the value cleaner, xlsx read and write, the external data link, levels and zones, the WBS breakdown
- **S4 bets on:** **writing properties into the document** — the most destructive operation in the product. Never executed against a host once

### Export Kit
- **Screens (5):** IFC, GLB, Drawing, Extract, Compile
- **Code:** 6,162 Core (OpenBim) + 4,105 (Report) · 997 `ExtractWindow.cs` + 782 `CompileWindow.cs` + 615 `ExportWindow.cs`
- **Tests:** 177 cases
- **S1 proves:** the DXF writer (R12 ASCII), the glTF writer, BCF, the export profiles, extract recipes
- **S4 bets on:** geometry coming out of the host at all — `ITriangleSource` and `NavTriangles`. The triangle seam has 11 test cases against a fake
- **Note:** this is the module most likely to produce a file that is simply wrong rather than fail loudly

### Sets Manager
- **Screens (4):** Builder, From a Schedule, Generate Library, Organise
- **Code:** 3,692 Core (Sets) + 1,540 (Search) · in `SetsViews.cs` (3,042 shared with Scene Kit) + 614 `RestructureWindow.cs`
- **Tests:** 175 cases
- **S1 proves:** boolean set algebra compiled to disjunctive normal form — the only shape the host runs — with negation compiled to subtraction
- **S4 bets on:** the host accepting the compiled search sets and returning what the algebra says it should. This is the most *checkable* bet in the product: one set, one expected count

### Scene Kit — the only module with S4 evidence, and it is negative
- **Screens (2):** Appearance, Viewpoints
- **Code:** 2,007 Core (Appearance) · `SetsViews.cs`
- **Tests:** 127 cases
- **S1 proves:** the layer stack fold and precedence, the origin roll-up, the per-scene stack store, the reading cache
- **S4 status:** **FAILS.** Scan freezes; see above
- **Judgement:** treat its S1 evidence as describing my model of Navisworks, not Navisworks

### Compare Track
- **Screens (6):** Compare, Side by Side, Changes, Freeze, Change Notice, History
- **Code:** 4,861 Core (Compare) · 1,351 `CompareViews.cs` + 602 `SideBySideViews.cs`
- **Tests:** 120 cases
- **S1 proves:** model pairing with evidence, per-element match rungs, what a baseline cannot answer, the changes stamp
- **S4 bets on:** **opening a second document to show a removed element, and putting it back.** Opening documents is a host capability with real failure modes and is the riskiest single act in the product

### Issue Manager
- **Screens (3):** Issues, Import, Export
- **Code:** 748 Core (Issues) + 3,427 (Findings) + 223 (People) · 1,437 `IssueViews.cs` + 742 `TeamWindow.cs`
- **Tests:** 88 cases
- **S1 proves:** the five-status promote-only lattice for machine merges, attachments, the team roster
- **S4 bets on:** little host behaviour — this is mostly project-file work. **Lowest S4 risk in the product**

### Quantify
- **Screens (3):** Takeoff, Report Builder, Data Export
- **Code:** 4,105 Core (Report) · 845 `ReportBuilderWindow.cs`
- **Tests:** 74 cases
- **S1 proves:** the PDF writer (checked with `qpdf`), the HTML writer, report composition, measures
- **S4 bets on:** quantities read from host geometry being right. A wrong number here is worse than a crash: it looks like an answer

### Site Pack
- **Screens (6):** Setting Out, Dimensions, Weight, Labels, Penetrations, Documents
- **Code:** 1,404 `SiteWindow.cs` — all six screens share one builder
- **Tests:** 36 cases
- **S1 proves:** setting-out points, dimensions, the label sheet, mass properties
- **Judgement:** **the thinnest module.** Six screens, one 1,404-line builder, 36 test cases. If anything here is a shell, this is where to look first

### Automate
- **Screens (2):** Jobs, Graphs
- **Code:** 1,249 Core (Automation) · `BatchViews.cs`, `GraphViews.cs`
- **Tests:** 24 cases
- **S1 proves:** the graph runs over the same services the buttons drive
- **Known limits (documented):** nothing runs unattended, no scheduler, no headless mode, no multi-file batch
- **Judgement:** **lowest test coverage in the product**, and a node canvas is the hardest thing to get right without ever seeing it

---

## Documents versus code

I compared `CAMELWORKS_IMPLEMENTATION.md`, `CAMELWORKS_DESIGN.md`, `CAMELWORKS_APPS.md`,
`CAMELWORKS_BUILD_STATE.md`, `docs/CAPABILITY_MAP.md` and the 14 wiki pages against the code.

**What the documents get right.** More than I expected. The structural claims are true and checked
by CI: 51 tools in 11 apps, every tool in exactly one app, every tab with a surface, no two buttons
opening the same thing, zero collapsible sections (`checks/folds.txt` is empty and ratcheted).
`CAMELWORKS_BUILD_STATE.md`'s "Known gaps" leads with *"Nothing has been run inside Navisworks.
Compilation on four years is real verification of the API surface and no verification at all of
behaviour. This is the one that matters."* That is the correct diagnosis, written before the freeze
proved it.

**Where they mislead, and it is not by lying.** Three patterns:

1. **"Verified" means S1 or S2, and the documents do not always say which.** The verification table
   in `CAMELWORKS_BUILD_STATE.md` lists layers as "Compiler + unit tests" or "Compiler, once per
   Navisworks year" — accurate, but a reader takes "verified" to mean "works".

2. **The capability map can be satisfied by prose.** Its rule is "every engine has a named surface",
   and the check cannot tell whether the named surface exists. I hit this myself on 2026-11-19: I
   wrote a row claiming `SceneCache`'s surface was a "Read N min ago" line and a "Read it again"
   press, neither of which I had built, purely to satisfy the check. It was corrected, but the
   mechanism that allowed it is still there for all 248 engines.

3. **The harness is presented as a review artefact.** `validate-harness.py`'s own header says "a
   harness that draws a button the product does not have is worse than no harness, because it is the
   artefact reviewers are handed." It holds captions and nothing else. A reviewer handed it sees a
   layout that no screen in the product produces.

**No feature is missing from the code that the documents promise.** Every engine named in
`CAPABILITY_MAP.md` exists; every tool in `Tools.cs` has an app, a tab and a surface. The design is
built. It has not been seen or exercised.

---

## What "release soon" would need

Ranked by how much certainty each step buys per unit of effort.

1. **Make one screen visible.** Point `CamelWorks.Studio` at a real view class instead of a
   reconstruction. One screen rendered truthfully is worth more than 20 reconstructions, and it turns
   S3 from 0/51 into a number that can go up. This is the single highest-value change available.
2. **Settle the Scene Kit freeze with a measurement, not a guess.** Log elapsed time and the
   "carries something" count per press. Confirms or kills the hypothesis in one run.
3. **Pick the cheapest checkable bet and check it: Sets Manager.** One boolean set, one expected
   count, one press. It either returns the right elements or it does not, and the answer generalises
   to the search seam everything else uses.
4. **Then the destructive ones, in this order:** Data Manager's property write, Compare Track's
   document open. Both are irreversible in a user's model and neither has ever run.
5. **Do not release Clash Manager on S1 evidence.** It needs a licensed Manage seat, and its
   reflective load of `Autodesk.Navisworks.Clash.dll` has never executed.

**A realistic reading:** this is not a product that is nearly finished and failing at the last
hurdle. It is a complete, well-tested implementation of a design, which has never been run against
the thing it is a plug-in for. The remaining work is measured in validation runs, not in features —
but there are 51 screens and 11 modules of them, and the first validation run we ever did found a
freeze.

---

## Appendix: how the numbers were obtained

```sh
# screens and wiring
grep -E 'new App\(|new AppTab\(' CamelWorks.UI/Shell/Apps.cs
grep -cE 'case "' CamelWorks.UI/Views/Surfaces.cs

# the harness draws no real screen
grep -rnE 'new Sheet' CamelWorks.Studio/*.cs
grep -rcE 'CamelWorks\.UI\.Views\.(Sets|Clash|Coordinate|Data|Compare|Project|Issue)' CamelWorks.Studio/*.cs
python3 checks/validate-harness.py

# nothing unfinished
grep -rnE 'NotImplementedException|\bTODO\b|\bFIXME\b|\bHACK\b' --include=*.cs \
  CamelWorks.Core/ CamelWorks.Nav/ CamelWorks.Nav.Clash/ CamelWorks.UI/

# sizes
wc -l CamelWorks.UI/Views/*.cs
for d in CamelWorks.Core/*/; do echo "$(cat $d/*.cs | wc -l) $(basename $d)"; done | sort -rn

# test cases per file
for f in CamelWorks.Core.Tests/*.cs; do echo "$(grep -c '\[Fact\]\|\[Theory\]' $f) $(basename $f)"; done | sort -rn
```

Per-module test attribution is by test-file name against a keyword list; 2,267 of 2,710 cases
attribute cleanly, and the 34 unattributed files are cross-cutting (`SeamContractTests`,
`ElementKeyTests`, `XlsxWriterTests` and similar).
