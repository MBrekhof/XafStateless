# CARD-3656: a graphical designer (canvas) for the workflow definition

Status 2026-12-20: built. Martin's answers to the questions below: 1 a, 2 a, 3 a, 4 a ("start with the recommended answers as
starting position"). What was built differs from the plan text where the corrections say so, and in these names:
`DefinitionEdit` (the edit operations and the layout), `DefinitionPartController` (the popups), `DefinitionReferenceController`
(the key cascade). The Task 1 spike passed as corrected: an unsaved state of an unsaved definition opens in the popup, takes an
effect, reopens, and one Save stores it all (`DefinitionPartTests`). It also covers rule sets, which are opened the same way.

Written by Mistral Vibe 3.1.4 (session
`7dbfc5d0-dd22-0a8c-a26d-89d46a7457ca`, 3.9 minutes, 2,052,961 input tokens of which 1,938,944 cached, 31,658 output).
Its unedited text and the brief are in `docs/reviews/2026-12-20-CARD-3656/`.

## Corrections after the check (Claude, 2026-12-20): these override everything below

Checked against this repository and the DevExpress 26.2.3 source (paths relative to
`Components\Sources\DevExpress.ExpressApp`). Nothing was run: what only a run can show is in the Task 1 spike.

**Errors**

1. **The popup call in decision 6 would throw.** `CreateDetailView(View.ObjectSpace, state)` makes a root view, and a second
   root view on an object space that already has an owner throws `AlreadyUsedObjectSpace`
   (`DevExpress.ExpressApp/CompositeView.cs:295-303`). The definition view is that owner, so "the root space has none" is
   wrong too. Use `CreateDetailView(View.ObjectSpace, state, View)`: with the same object space it makes a non-root view
   (`XafApplication.cs:2312-2320`), which does not dispose the object space on closing (`CompositeView.cs:73-84`).
   A nested object space is no alternative: in EF Core it is a separate `DbContext`
   (`DevExpress.ExpressApp.EFCore/EFCoreObjectSpace.cs:862-866`), which cannot see unsaved states.
2. **Cancel in the popup cannot be `ReloadObject`.** It is `DbContext.Entry(obj).Reload()` (`EFCoreObjectSpace.cs:925-927`):
   it also throws away the node's earlier unsaved edits (a move, a caption) and leaves added effects in place. The first
   version has **no Cancel in the popup**: one Close button, edits apply as they do in the form, and leaving the definition
   without saving discards them. Assumption A4 and the Cancel tests in Tasks 1 and 6 lapse.
3. **"Canvas to form: same object space" holds for the lists, not for the rows opened from them.** A row of the States or
   Transitions list opens in its own tab with its own `DbContext` (`XafApplication.cs:2174-2183`, with item 1). So with
   unsaved canvas changes:
   - a node just added on the canvas cannot be opened from the list: the other context looks it up in the database;
   - saving a row in its tab raises the definition's lock version (`DefinitionGuard.cs:146`), so the definition's own Save
     is then refused as changed meanwhile, and Refresh drops the unsaved canvas work.

   Fix: on the definition view, opening or adding a row in those two lists uses the same popup in the same object space.
   This changes how the forms open: question 2.

**Gaps**

4. **Edges that straight lines cannot show:** two actions between the same two steps, a step that leads back to itself, and
   a pair of edges in opposite directions. Task 3 draws parallel edges apart, a self-loop as a loop and every edge with an
   arrowhead and its own label, with a test for each.
5. **Automatic placement.** A plain grid makes every existing workflow unreadable on first opening. Place unpositioned nodes
   in layers instead, by distance from the initial state, unreachable ones last. Compute it in C# so it is unit-tested, not in
   `canvas.js`. The first move stores the position of every node, or the rest would shift when a state is added.
6. **Key rename.** Cascade only when the new key is not empty and no other state has it; otherwise typing an existing key
   merges two states' transitions, and correcting it moves both. Until then the validator reports the problem as today.
7. **Default action name.** It must be unique per source step ("Next", "Next 2"): duplicates are a validation error
   (`WorkflowValidator.cs:46-47`).
8. **Script loading.** The view item imports `_content/XafStateless.Blazor/canvas.js` as a JavaScript module, as DevExpress
   documents for widgets in XAF (docs 405935), and the styles ship in the component. Hosts then have no page to edit, and
   `_Host.cshtml` stays as it is.
9. **`CanvasEditService`** has no state: a static class, not registered.
10. **Task 5's "interaction count" assertion** becomes: from adding the step to Publish, the journey opens no tab and presses
    no Refresh.

**Assumptions settled**

- A2: Z.Blazor.Diagrams 3.0.5 is MIT (its nuspec). Its dragging over a Blazor Server circuit stays unverified.
- A3: confirmed in the 26.2.3 `dx.all.js`.
- A6: documented by DevExpress (405935 calls .NET from a widget through `DotNetObjectReference`). The spike still runs it.

**Task 1 (spike), as corrected:** in the running demo, on a draft with an unsaved new state: open it in the popup as in item
1, change its caption and kind, add an effect and a locked member, close, and see the change on the definition view; open the
same unsaved state from the States list through the popup; save, and find everything in the database. Then close a popup and
check that the definition view still works. If a non-root popup cannot do this, stop and bring the alternatives to Martin:
the separate-tab fallback below has the problem of item 3.

## Questions for Martin (these replace the list at the end)

1. Which canvas: (a) **our own small one, in plain HTML and SVG: no dependency and no licence question, but ours to
   maintain**; (b) Z.Blazor.Diagrams (MIT, a new dependency for every host, dragging runs through the server); (c) DevExtreme
   Diagram, where every host adds DevExpress's engine script itself?
2. Rows of the States and Transitions lists on the definition: (a) **open in the same popup as the canvas**; (b) keep their
   own tab, with the conflict of item 3?
3. When a state is renamed or deleted in the forms: (a) **update or remove its transitions, as on the canvas**; (b) only on
   the canvas, and the forms keep reporting the broken transitions?
4. Panning and zooming: (a) **in the first version, as n8n has them**; (b) later, as the plan below proposes?

Decided without asking, veto any: positions are two nullable columns on `WorkflowState`, added by the host's normal schema
update; a new version copies the positions; the Mermaid diagram stays on the definition view.

---

*Below: the plan as Mistral Vibe wrote it.*

## Goal

Give the designer an n8n-like canvas on the existing `WorkflowDefinition` detail view: place step nodes, drag connections between them, open a node to configure it. A small first version that edits the same `WorkflowState` / `WorkflowTransition` rows the forms edit, through the view's object space, with the guards, validation and Publish gate unchanged.

## What the user sees

1. The designer opens a Draft definition and switches to the new **Design** tab next to the States and Transitions tabs the journey already clicks (tests/XafStateless.E2E/DesignerJourneyTests.cs:60,85). The canvas draws every state as a node colored by Kind (the palette of `WorkflowMermaid.KindStyle`, src/XafStateless.Engine/WorkflowMermaid.cs:12-18) and every transition as an edge labeled with its Trigger; the initial state carries a marker.
2. **Add a step**: "Add step" puts a node on the canvas with a generated key and the caption "New state"; double-clicking it opens the node's XAF detail view as a popup, where Caption, Kind, Task role, Wait minutes, locked members and effects are edited with the existing editors.
3. **Connect**: drag from a node's port to another node; an edge appears with a default trigger name; double-clicking the edge opens the transition's popup (action name, criteria, required role, order).
4. **Move**: drag a node — it follows the pointer in the browser; the position is sent once on drop.
5. **Re-route**: drag an edge's end arrow onto another node.
6. **Delete**: select a node or edge and press Delete; a node takes its transitions with it.
7. **Set initial**: an affordance on the selected node marks it as the initial state.
8. Validation behaves as today: a problem state's node turns red with its message, definition-level messages list under the canvas, Publish and Dry run stay disabled until valid (src/XafStateless.Module/Controllers/DefinitionController.cs:86-121).
9. Save — or Publish, which saves first (DefinitionController.cs:151-153) — commits everything; closing the tab with pending changes asks, and discarding rolls the canvas back to the saved graph. On a Published or Retired definition the canvas is read-only: nodes and edges draw, nothing drags, no add/connect/delete.

## Design

### 1. Canvas technology

| | Licence / redistribution | Dependency risk | Blazor Server latency while dragging | Dark theme | Playwright testability | Own code |
|---|---|---|---|---|---|---|
| dxDiagram | Engine script (`devexpress-diagram`) is commercial, not in the offline packages (fact checked 2026-12-20); bundling it into this MIT package is the blocker | None new, but licence-blocked | Widget-side, server round-trips possible | DevExpress-themed | Widget DOM, harder to drive by role | Low |
| Z.Blazor.Diagrams 3.0.5 | Believed MIT (UNVERIFIED, A2) | New NuGet dependency in every host | Drag behavior over the circuit unverified | Own CSS needed | Blazor-rendered DOM, drivable | Medium |
| Bundled MIT JS library (drawflow 0.0.60, stale since 2024; `@xyflow/*` framework-oriented) | MIT, bundled like mermaid.min.js today | New vendored dependency we do not control | None (all browser) | Own CSS | DOM drivable | Medium (bridge + rendering) |
| **Own canvas: HTML nodes + one SVG edge layer, Pointer Events, plain wwwroot script** | **MIT, nothing new to redistribute** | **None** | **None: drag is browser-only, one server call per discrete operation** | **Reuse the verified `dxbl-theme-dark` observer (src/XafStateless.Blazor/wwwroot/diagram.js:24-46)** | **Real DOM with roles/labels, same style as DesignerJourneyTests and DiagramMarkupTests** | **Bounded: v1 has no auto-layout, no routing around nodes, no pan/zoom beyond fit** |

**Decision: our own small canvas**, as a plain script in `wwwroot` loaded before `blazor.server.js` — the pattern `diagram.js` already establishes (diagram.js:1-9; demo/XafStateless.Demo.Blazor.Server/Pages/_Host.cshtml:36-38). Rejected: dxDiagram (licence, not technology); Z.Blazor.Diagrams (new dependency plus unverified drag latency, for a feature set small enough to own); a vendored JS library (kept as the fallback if the Task 3/5 effort explodes, risk 2). This choice is put to the owner as open question 1.

### 2. Where it lives in XAF

**Decision: a new custom view item `CanvasViewItem` on `WorkflowDefinition_DetailView` only, as its own "Design" tab**, placed through the module's `Model.DesignedDiffs.xafml` — the same mechanism that places the Diagram item today (src/XafStateless.Blazor/Model.DesignedDiffs.xafml:4-12) — using the same view-item pattern as `DiagramViewItem` (`IComponentContentHolder` + `IComplexViewItem`, src/XafStateless.Blazor/DiagramViewItem.cs:23-40). A tab gives the canvas the full detail-view area next to the States/Transitions tabs.

- **Relation to Mermaid**: the Mermaid Diagram item stays untouched on both detail views (Model.DesignedDiffs.xafml:14-22). It remains the read-only picture and the only diagram on `WorkflowInstance_DetailView`, where no canvas appears (instances are runtime-owned rows). Whether Mermaid should later leave the *definition* view is open question 5.
- **Read-only enforcement**: the canvas checks `DefinitionState.Draft` itself before offering any edit; the guard refuses non-Draft writes underneath regardless (src/XafStateless.Module/Services/DefinitionGuard.cs:11-24), and `DefinitionController` already sets `View.AllowEdit["NotDraft"]` (DefinitionController.cs:73-77).
- Rejected: a separate canvas DetailView opened by an action (an extra tab to manage, and the definition header actions would not be beside it); replacing the States/Transitions tabs (forms must stay).

### 3. Node positions

**Decision: two nullable `double` columns `CanvasX` / `CanvasY` on `WorkflowState`, `[Browsable(false)]` so no form shows them; NULL = not positioned.**

- **Definitions that have none** (every existing row, and any state added through the forms): the canvas auto-places unpositioned nodes on a deterministic grid computed in canvas.js — no stored layout, no layout algorithm in v1.
- **New version**: `DefinitionService.NewDraft` copies the definition field by field (src/XafStateless.Module/Services/DefinitionService.cs:34-62); it must copy `CanvasX`/`CanvasY` too, so a new draft keeps the published layout (open question 6).
- **Published**: read-only canvas plus guard refusal; positions cannot change (DefinitionGuard.cs:11-24).
- **Concurrency**: a position write is an ordinary `WorkflowState` modification, so the guard's Touch on every child write applies (DefinitionGuard.cs:146) and a Publish racing a canvas move collides on the definition row exactly like a form edit. Positions ride the normal Save — never a side channel, so "nothing the canvas sends is trusted" holds.
- **Schema for hosts**: two nullable columns added by XAF's schema update (the package ships no migration, docs/integrating.md:24); existing rows stay NULL and auto-place. This is a schema change for hosts already running the packages — open question 2.
- **Engine purity**: positions never enter `WorkflowDef`/`StateDef` (src/XafStateless.Engine/WorkflowDef.cs:33-52); `DefinitionMapper.ToDef` (src/XafStateless.Module/Services/DefinitionMapper.cs:11-24) and `DefinitionStore`'s raw reads (src/XafStateless.Module/Services/DefinitionStore.cs:49-90) ignore them.
- Rejected: one JSON layout column on `WorkflowDefinition` keyed by state Key — breaks on key rename and needs id remapping inside `NewDraft`; per-row columns survive both naturally.

### 4. Edit flow between browser and object space

One operation at a time. The browser sends only ids and coordinates, never a serialized definition; every server call re-reads the current object from the view's object space and mutates the entity graph. The guard and validator run on save exactly as today.

| Operation | Browser only | Server (one call per discrete operation) |
|---|---|---|
| Add node | click; draws when the answer returns | creates `WorkflowState` via `ObjectSpace.CreateObject`, generated Key, caption "New state", adds to `definition.States` (src/XafStateless.Module/BusinessObjects/WorkflowDefinition.cs:31) |
| Move node | the whole drag: pointermove transforms the element locally | pointer-up only: sets `CanvasX`/`CanvasY` |
| Connect | drag preview from the port | drop on a target: creates `WorkflowTransition` with FromKey/ToKey from the two states' Keys, a default Trigger, Order = max+1 (src/XafStateless.Module/BusinessObjects/WorkflowTransition.cs:23-31) |
| Re-route | drag preview of the edge end | drop: updates FromKey/ToKey on the existing transition |
| Delete node / edge | select + Delete key | removes from the collection + `ObjectSpace.DeleteObject`; a node delete also deletes its transitions and clears `InitialStateKey` if it matched (WorkflowDefinition.cs:27) |
| Set initial | click on the affordance | sets `definition.InitialStateKey` |
| Configure | double-click / Enter | opens the XAF popup (decision 6); its editors write the same objects |

- **When saved**: never automatically. Canvas operations mark the object space modified exactly like form editors; the user's Save commits. Publish, Dry run and New version save first (DefinitionController.cs:127-129,151-153,170), and Publish refuses while changes are pending (DefinitionService.cs:104).
- **Cancel**: XAF's standard close-with-changes prompt; discarding rolls back the object space, `ObjectSpace.Reloaded` fires, and the canvas re-renders from the reloaded graph — `DiagramViewItem` already re-renders on `Reloaded` (DiagramViewItem.cs:36-40,55).
- **Form edit → canvas**: `ObjectSpace.ObjectChanged` (subscribed the same way as DefinitionController.cs:45) re-renders the canvas; validation results arrive through `IDefinitionValidationListener` (DefinitionService.cs:12-14), which `DefinitionController` pushes to every view item on each change (DefinitionController.cs:118).
- **Canvas → form**: same object space, same entities; the States/Transitions lists refresh through XAF's normal propagation plus the explicit refresh `DefinitionController` already performs (DefinitionController.cs:119).

### 5. `Key` identity

`Key` is the string transitions refer to (FromKey/ToKey, WorkflowTransition.cs:23-28; InitialStateKey, WorkflowDefinition.cs:27).

- **New node**: the server generates the key from the caption, slugified, deduplicated with `-2`, `-3`… against the definition's existing keys; the user can rename it in the popup.
- **Renamed key**: a small module controller (not the canvas) cascades on `ObjectSpace.ObjectChanged`: when a `WorkflowState.Key` changes, every transition's FromKey/ToKey and the definition's InitialStateKey are updated. This also fixes the same rename done through the forms, which today leaves dangling references that only validation reports — a behavior change, open question 3.
- **Deleted node**: the delete operation removes the transitions whose FromKey/ToKey equal the key and clears InitialStateKey if it pointed there; the same controller cascades deletes done through the forms (`ObjectSpace.ObjectDeleted`) — open question 4.

### 6. Configuring a node

**Decision: an XAF popup detail view over the view's own object space**, proven by the Task 1 spike; the fallback is today's separate tab.

- **APIs relied on**: `Application.CreateDetailView(View.ObjectSpace, state)` — the same call `NewVersion` uses (DefinitionController.cs:135) — shown through `ShowViewParameters.CreatedView` with `TargetWindow.NewModalWindow` (DevExpress Sources, ShowViewStrategyBase.cs:47-52); `DialogController` (DevExpress.ExpressApp.SystemModule) with `SaveOnAccept = false` so OK closes without committing the whole object space (the setting the Dry run popup already uses, DefinitionController.cs:162) — the editors have already written the object, so OK simply closes.
- **Why the same object space is safe**: `DialogController` throws `IncompatibleParametersCombinationOnViewChanged` only when the popup view's object space has an Owner (a nested space) — DevExpress Sources, DialogController.cs:95-97; the definition view's root space has none. Unsaved aggregated children are exactly what today's nested tabs edit and save together with the definition (DesignerJourneyTests.cs:70,83), so an unsaved new `WorkflowState` in that space is showable in principle — UNVERIFIED for the modal case (A1), hence the spike.
- **Cancel inside the popup**: subscribe `DialogController.Cancelling` (DialogController.cs:146-147,234); for a persisted object call `IObjectSpace.ReloadObject` (DevExpress Sources, IObjectSpace.cs:145) to discard its edits; for a new object remove it from the parent collection and `ObjectSpace.DeleteObject`. Whether `ReloadObject` also discards edits to the aggregated Effects collection is UNVERIFIED (A4) — the spike tests it with an added effect.
- **Effects, locked members, criteria included**: the popup shows the standard `WorkflowState_DetailView` / `WorkflowTransition_DetailView`, so the string-lookup editors, the criteria editor, the per-Kind appearance rules (WorkflowState.cs:15-19; WorkflowTransition.cs:15-19) and the effects nested list all come along unchanged. Rule sets stay form-only in v1 (WorkflowDefinition.cs:33).
- Rejected: a hand-built side panel — it would mean rebuilding the effects list, multi-lookup and criteria editors outside a DetailView, against "reuse what exists"; the existing separate tab — proven (DesignerJourneyTests.cs:60-89) but it is the tab-and-refresh journey the canvas exists to beat, kept as the spike fallback.

### 7. Validation on the canvas

State findings (`Finding.State != null`, src/XafStateless.Engine/WorkflowValidator.cs:17) mark the node red with the message as tooltip/badge — the same findings that color the States list today (WorkflowState.cs:38 via `StateProblems`). Definition-level findings (`State == null`) list under the canvas, as they do under the Mermaid diagram (src/XafStateless.Blazor/Diagram.razor:44-49). Publish/Dry run gating is untouched (DefinitionController.cs:103-121). The canvas implements `IDefinitionValidationListener` exactly as `DiagramViewItem` does (DiagramViewItem.cs:25,57-61).

### 8. Accessibility and keyboard (v1)

Nodes and edges are focusable DOM elements with roles and accessible names, so Playwright drives them by role as the E2E does throughout DesignerJourneyTests.cs. Tab cycles the nodes; Enter opens the configuration popup; Delete deletes the selection; arrow keys nudge the selected node (one server call per key release). Everything the canvas does remains doable through the States/Transitions forms, which stay fully keyboard-accessible — the canvas is an additional editor, never the only one. Out of v1: full keyboard-only graph construction, screen-reader announcements of graph structure, touch gestures.

### 9. Scope of the first version

See Scope below.

## Scope

**In (v1):** the Design tab on the definition detail view (Draft editable, Published/Retired read-only); add, move, connect, re-route, delete nodes and connections; set the initial state; configure nodes and edges through XAF popups with all existing editors; persisted node positions with deterministic auto-placement for unpositioned nodes; validation markings and definition-level messages; key rename/delete cascades; light and dark themes; basic keyboard support; Playwright coverage.

**Out for now (named, not designed):** an auto-layout button beyond the deterministic grid; edge routing around nodes (straight/curved lines only); pan/zoom beyond fit-to-width; multi-select, copy/paste; an undo/redo stack (Cancel's rollback is the only undo); rule-set nodes on the canvas; dry run from the canvas; a canvas on `WorkflowInstance_DetailView`; minimap, swimlanes, grouping; inline edge-label editing (popup only); import/export.

## Tasks in build order

### Task 1 — Spike: popup over unsaved aggregated objects, and the JS→server call (riskiest)

**Files:** temporary controller + view item (in `src/XafStateless.Blazor` behind a spike flag, removed or converted afterwards); a scratch Playwright script in `tests/XafStateless.E2E`; findings recorded in the task report.
**What it proves:** (a) `CreateDetailView(view.ObjectSpace, newState)` shown as `NewModalWindow` with `DialogController.SaveOnAccept = false` opens over an unsaved new `WorkflowState`; editing Caption and OK leaves the change unsaved in the parent view; Cancel reverts — `ReloadObject` for a persisted state (including an added effect child), collection removal + `DeleteObject` for a new one. (b) A custom view item's component receives a JS interop call via `DotNetObjectReference` that creates a `WorkflowState` in the view's object space, and the States nested list shows it without a manual refresh.
**Stop criterion:** if (a) throws or cannot show an unsaved new object modally in Blazor, decision 6 falls back to the existing tab target (proven by DesignerJourneyTests.cs:60-89) and the spike records why; if (b) fails, the invokable methods move onto the canvas component itself. Either outcome commits on its own: `Spike: canvas integration points (CARD-3656)`.

### Task 2 — Position columns

**Files:** modify `src/XafStateless.Module/BusinessObjects/WorkflowState.cs` (add `CanvasX`/`CanvasY`, `[Browsable(false)]`); modify `src/XafStateless.Module/Services/DefinitionService.cs` (`NewDraft` copies them); modify `docs/integrating.md` (schema note).
**Tests (Module, LocalDB):** `NewDraft` copies positions; a position-only change is allowed on a Draft and refused on a Published definition; `DefinitionMapper`/`DefinitionStore` ignore the columns.
**Commit:** `Module: canvas position columns on WorkflowState (CARD-3656)`.

### Task 3 — Canvas view item, read-only render

**Files:** create `src/XafStateless.Blazor/CanvasViewItem.cs`, `Canvas.razor`, `CanvasModel.cs`, `wwwroot/canvas.js`, `wwwroot/canvas.css`; modify `src/XafStateless.Blazor/Model.DesignedDiffs.xafml` (Design tab on `WorkflowDefinition_DetailView` only); modify `demo/XafStateless.Demo.Blazor.Server/Pages/_Host.cshtml` (script tags before `blazor.server.js`).
**Interfaces:** `CanvasModel : ComponentModelBase` with property names matching the razor `[Parameter]`s (the `DiagramModel` pattern, src/XafStateless.Blazor/DiagramModel.cs:6-11); `canvas.js` exposes `window.workflowCanvas.render(element, snapshot)` where the snapshot is `{ nodes: [{ id, key, caption, kind, x, y, problem, initial }], edges: [{ id, from, to, trigger }] }` built from `DefinitionMapper.ToDef` plus the position columns; read-only when the definition is not Draft; implements `IDefinitionValidationListener`.
**Tests:** a blank-page Playwright test in the style of DiagramMarkupTests.cs:27-48 — canvas draws light and dark, markup in captions/triggers draws as text, no external requests; E2E: the Design tab draws the seeded v1 graph and is read-only on the Published v1.
**Commit:** `Blazor: read-only workflow canvas tab (CARD-3656)`.

### Task 4 — Edit operations, server side (UI-free)

**Files:** create `src/XafStateless.Module/Services/CanvasEditService.cs`; create `src/XafStateless.Module/Controllers/CanvasKeyCascadeController.cs` (rename/delete cascade, decision 5).
**Interfaces:**
```csharp
public sealed class CanvasEditService {
    public WorkflowState AddState(IObjectSpace os, WorkflowDefinition d, string caption);            // generated unique key
    public void MoveState(WorkflowState s, double x, double y);
    public WorkflowTransition Connect(IObjectSpace os, WorkflowDefinition d, string fromKey, string toKey); // default trigger, Order = max+1
    public void Reconnect(WorkflowTransition t, string? fromKey, string? toKey);
    public void DeleteState(IObjectSpace os, WorkflowDefinition d, WorkflowState s);                  // + its transitions + initial key
    public void DeleteTransition(IObjectSpace os, WorkflowDefinition d, WorkflowTransition t);
    public void SetInitial(WorkflowDefinition d, string key);
}
```
Every method refuses when `d.State != DefinitionState.Draft`. Being UI-free in the Module, it is testable without a browser and reusable by any future caller.
**Tests (Module, LocalDB):** one per operation; key dedup (`new-state`, `new-state-2`); connect sets FromKey/ToKey/Order; delete cascades transitions and clears InitialStateKey; the cascade controller rewrites FromKey/ToKey/InitialStateKey on rename and cleans up on delete, from a form-style change too; every operation refused on a Published definition; the guard still refuses direct published edits.
**Commit:** `Module: canvas edit operations and key cascade (CARD-3656)`.

### Task 5 — Canvas interactivity (browser) and wiring

**Files:** modify `src/XafStateless.Blazor/wwwroot/canvas.js` (Pointer Events: node drag with local preview + one `MoveState` call on pointer-up; port drag → `Connect`; edge-end drag → `Reconnect`; selection; Delete key; double-click → configure request); modify `Canvas.razor` / `CanvasViewItem.cs` (`DotNetObjectReference` invokable methods delegating to `CanvasEditService`; re-render on `ObjectChanged`, `Committed`, `Reloaded` and `OnValidated`; circuit-error handling copied from Diagram.razor:97-103).
**Tests (E2E):** the canvas journey — add a finance node, connect approval→finance and finance→decide-amount, Publish disabled while finance has no way out, enabled after; assert the interaction count beats what DesignerJourneyTests.cs:60-114 spends on the same change (tabs, New buttons, SaveAndCloseTab, Refresh).
**Commit:** `Blazor: canvas editing — add, move, connect, delete (CARD-3656)`.

### Task 6 — Node and edge configuration popup

**Files:** create `src/XafStateless.Module/Controllers/CanvasConfigureController.cs` (or fold into `DefinitionController`) implementing the Task 1 outcome — popup per decision 6, fallback tab; Cancel semantics per decision 6.
**Tests (E2E):** double-click a node, edit caption/kind/task role, add a Notify effect and a locked member in the popup, OK → the canvas node updates without a manual refresh; Cancel reverts; the edge popup edits trigger and criteria.
**Commit:** `Module+Blazor: configure canvas nodes and edges in XAF popups (CARD-3656)`.

### Task 7 — Keyboard, themes, docs, full journey

**Files:** modify `wwwroot/canvas.js` / `canvas.css` (focus, tab order, Enter/Delete/arrows, aria roles and names); modify `README.md` and `docs/integrating.md` (script tags, position schema, read-only behavior, cascade behavior).
**Tests:** E2E keyboard pass and a dark-theme screenshot; the whole existing E2E suite stays green (forms and Mermaid untouched); `dotnet test XafStateless.slnx` green.
**Commit:** `Blazor: canvas keyboard and themes; docs (CARD-3656)`.

## Risks

1. **The popup over unsaved aggregated objects fails in a Blazor modal.** Found early by the Task 1 spike with its stop criterion; the fallback (existing tab target) is already proven by DesignerJourneyTests.cs:60-89.
2. **Own-canvas effort explodes** (hit-testing, edge-end dragging, selection). Found in Tasks 3/5; the pre-agreed fallback is bundling an MIT JS library (decision 1) before writing more interaction code.
3. **JS interop circuit lifetime** (`DotNetObjectReference` disposal, disconnected circuits). Mitigated by copying Diagram.razor:97-103's `JSException`/`JSDisconnectedException` handling; found by the Task 5 E2E.
4. **Caption/trigger markup injection into the canvas DOM.** Found by the blank-page markup test in Task 3 (the pattern of DiagramMarkupTests.cs:50-80).
5. **The position schema change surprises hosts.** Mitigated by the integrating.md note in Task 2 and open question 2; XAF's schema update adds nullable columns only (docs/integrating.md:24).
6. **The rename/delete cascade changes form behavior.** Pinned by the Module tests in Task 4 and put to the owner (open questions 3-4) before Task 5 builds on it.
7. **Two designers on one draft.** Canvas moves collide exactly like form edits (guard Touch, DefinitionGuard.cs:146); inherited behavior, covered by Task 4's guard tests — no new mechanism.

## Assumptions

- **A1 UNVERIFIED** — `CreateDetailView` on the view's root object space + `TargetWindow.NewModalWindow` + `DialogController.SaveOnAccept = false` shows an unsaved new aggregated object modally in XAF Blazor, with OK/Cancel as decision 6 describes. Source-checked only that DialogController's throw requires an owned (nested) object space (DialogController.cs:95-97). Settled by the Task 1 spike (a).
- **A2 UNVERIFIED** — Z.Blazor.Diagrams 3.0.5's licence (believed MIT) and its drag behavior over a Blazor Server circuit; not read in source. Moot while decision 1 stands; revisited only if the Task 3/5 fallback triggers.
- **A3 UNVERIFIED** — dxDiagram throws E1041 without the commercial `devexpress-diagram` script; taken from the 2026-12-20 check, not re-verified in source. Moot: rejected on licence.
- **A4 UNVERIFIED** — `IObjectSpace.ReloadObject` (IObjectSpace.cs:145) discards a persisted object's unsaved edits including changes to its aggregated Effects collection. Settled by the Task 1 spike (a) with an added effect.
- **A5 UNVERIFIED** — a layout group added via `Model.DesignedDiffs.xafml` appears as a new detail-view tab next to States/Transitions; the current diff only adds a `LayoutItem` to the Main group (Model.DesignedDiffs.xafml:8-11). Settled in Task 3 by running the demo.
- **A6 UNVERIFIED** — JS→.NET calls via `DotNetObjectReference` from a custom view item's component work under the XAF Blazor circuit; the repo's existing interop is .NET→JS only (Diagram.razor:76-103). Settled by the Task 1 spike (b).
- **A7 UNVERIFIED** — Pointer Events and the planned DOM structure behave identically in the E2E Chromium and current Edge/Chrome. Low risk; settled by the Task 5 E2E.

## Open questions for the owner

1. Canvas technology: (a) our own small HTML/SVG + Pointer Events canvas with no new dependency **(recommended)**; (b) the Z.Blazor.Diagrams NuGet package; (c) a bundled MIT JavaScript library; (d) dxDiagram — not offered, its engine script is commercially licensed.
2. Node positions for hosts already running the packages: (a) two nullable columns on `WorkflowState`, added by the host's schema update **(recommended)**; (b) one JSON layout column on `WorkflowDefinition`; (c) no persistence — positions last only for the session.
3. Renaming a state `Key`: (a) cascade the new key into all transitions and the initial state, from the canvas and the forms alike **(recommended)**; (b) keep today's behavior — dangling references surface as validation findings.
4. Deleting a state: (a) delete its transitions and clear the initial-state reference everywhere, forms included **(recommended)**; (b) cascade on the canvas only; (c) no cascade — validation reports the dangling transitions.
5. The Mermaid diagram on the definition detail view once the canvas exists: (a) keep both in v1 **(recommended)**; (b) remove the Mermaid item from the definition view only, keep it on instances; (c) decide after the first canvas release.
6. New version (`NewDraft`): (a) copy the published version's node positions into the new draft **(recommended)**; (b) start the new draft with auto-placed nodes.
