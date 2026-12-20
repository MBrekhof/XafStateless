# Review: CARD-3656 round 1 (implementation)

## Answers to the questions

**Q1 — Browser call security.** No. Every `[JSInvokable]` edit method (`OnMove`, `OnConnect`, `OnReconnect`, `OnDelete`, `SetInitial`, `Add`) delegates to `CanvasViewItem.Edit()` (CanvasViewItem.cs:117-131), which checks `ReadOnly` (Draft + `View.AllowEdit`) and looks up ids only inside `d.States`/`d.Transitions` of the definition currently in the view (`State()`/`Part()` at CanvasViewItem.cs:133-135). A guessed Guid from another definition cannot match. `OnOpen` bypasses `Edit()` but `DefinitionPartController.AsPopup` sets `AllowEdit["NotDraft"]=false` for non-Draft (DefinitionPartController.cs:79-83), and for a Draft the popup's editability is governed by the same security that governs the forms. The part lookup for `Open` is scoped to the same collections the lists display.

**Q2 — `DefinitionPartController`.** One real gap found (Finding 1 below). The object-space swap in `NewObject_ObjectCreating` (line 50-55) disposes the nested OS that `GetObjectSpaceToShowDetailViewFrom` created (XafApplication.cs:2174-2188, `UseNestedObjectSpace` returns true at :696-698); for the default EF Core provider this is a freshly-created empty `EFCoreObjectSpace` (EFCoreObjectSpace.cs:862-866) and is safe to dispose. `CreateDetailView(os, part, source)` computes `isRoot = (source.ObjectSpace != objectSpace)` (XafApplication.cs:2312-2320), so the popup is non-root and `CompositeView.DisposeObjectSpace` does not dispose the shared OS on close (CompositeView.cs:73-84). `DialogController.SaveOnAccept=false` avoids the `IncompatibleParametersCombinationOnViewChanged` throw (DialogController.cs:95-97, gated on `SaveOnAccept`). The Accept action captioned "Close" closes without committing; the Cancel action is hidden. No leak or accidental commit found in the default configuration.

**Q3 — `DefinitionEdit.Renamed`/`Deleted`/`Delete`.** No sequence found that loses transitions or the initial state without the validator reporting it. The duplicate-key guards in `Renamed` (DefinitionEdit.cs:120-121) and `Deleted` (DefinitionEdit.cs:130-131) correctly refuse to cascade when references become ambiguous; the validator reports the dangling references as the plan specifies. `Delete` calling `Deleted` both directly and via `ObjectDeleted` (through `DefinitionReferenceController`) is idempotent: the second call finds no matching transitions and `InitialStateKey` already cleared. Rename-then-delete cascades correctly because `Deleted` reads `state.Key` (the new key) after the rename updated the transitions. Rollback/Refresh reloads from the database; the cascade firing during reload is harmless because the database values are consistent.

**Q4 — Canvas component lifetime.** Adequately protected. `DisposeAsync` disposes the `DotNetObjectReference` (Canvas.razor:138), so late JS calls fail on the .NET side and are caught by the JS `report` wrapper's `.catch`. `OnAfterRenderAsync` guards `canvas == null` during import (Canvas.razor:102). `CanvasViewItem.Edit` checks `ReadOnly` which includes `View is not { } view`, so a disposed view item refuses edits. Ids are Guids scoped to the current definition; a late call after navigation finds no match and is a no-op.

**Q5 — `canvas.js` gestures.** No wrong-edit or lost-edit sequence found. Renders during a gesture are deferred via `pending` (canvas.js:169-172). The preview line is in the `lines` SVG below the `nodes` div, so `elementFromPoint` during connect/reconnect drags hits nodes, not the preview line. Arrow-key nudges accumulate locally and report once on keyup (`keyDone`, canvas.js:254-258); a stale `nudged` surviving focus loss reports the correct (already visually applied) position late, not a wrong one. Delete on an already-deleted id is a no-op on the server (the `Live` filter excludes it). Pointer capture on `root` with `pointercancel` handled by `up()`.

**Q6 — Injection.** No. All user text (captions, triggers, problems, keys) goes through `textContent` (canvas.js `div()` and `svg("text",...).textContent`), `setAttribute` (aria-label, title — no HTML parsing), or Blazor's encoded rendering. Fill/stroke/color come from the fixed `WorkflowMermaid.KindStyle` dictionary (WorkflowMermaid.cs:12-18), not user input. `CanvasScriptTests.Markup_draws_as_text` proves markup draws as text.

**Q7 — `docs/integrating.md`.** Complete for the default host. It documents the `CanvasX`/`CanvasY` schema change, that the canvas imports its own script (no host page edit), the popup behavior, and the key cascade. It does not mention that `DefinitionPartController` overrides master-detail customizations on nested lists of the part types (see Finding 1) — a host that customized those lists to master-detail mode would see popups forced on them.

**Q8 — Assumptions and their tests.**

| Assumption | Test |
|---|---|
| Non-root popup over unsaved aggregated objects works modally | `DefinitionPartTests.Unsaved_parts_open_in_a_popup_and_the_definition_saves_them` |
| `CreateDetailView(os, part, source)` same-OS → non-root, OS not disposed on close | `DefinitionPartTests` (view still works after closing popups) |
| `SaveOnAccept=false` avoids the DialogController throw | `DefinitionPartTests` (popups open without error) |
| Design tab appears from `Model.DesignedDiffs.xafml` | `CanvasTests` (clicks the "Design" tab) |
| JS→.NET via `DotNetObjectReference` works in XAF Blazor | `CanvasTests`, `CanvasScriptTests` |
| Object-space swap in `NewObject_ObjectCreating` is safe | `DefinitionPartTests` (New button on States/Transitions/Effects) — default provider only; no test for hosts overriding `CreateObjectSpace` |
| `Positions()` does not modify the OS | `DefinitionEditTests.A_definition_without_positions_is_laid_out_in_columns` (`Assert.False(os.IsModified)`) |
| Key cascade logic | `DefinitionEditTests.A_renamed_key_takes_its_references_along_unless_they_become_ambiguous`, `Deleting_one_of_two_states_with_the_same_key_leaves_the_transitions` |
| Markup in captions/triggers draws as text | `CanvasScriptTests.Markup_draws_as_text` |
| Render during drag is deferred | `CanvasScriptTests.A_render_during_a_drag_waits_for_its_end` |
| Parallel edges / self-loops drawn apart | `CanvasScriptTests.Arrows_between_the_same_steps_are_drawn_apart` |
| New version copies positions | `DefinitionEditTests.A_published_definition_is_refused_and_a_new_version_keeps_the_positions` |
| Published definition refuses all `DefinitionEdit` operations | `DefinitionEditTests.A_published_definition_is_refused_and_a_new_version_keeps_the_positions` |
| Pointer Events identical in Edge/Chrome | **None** — only Chromium (Playwright) is tested |
| Module import URL `./_content/...` works in sub-path deployments | **None** — only tested at the root URL in the demo |
| `DefinitionReferenceController` event wiring (not just `DefinitionEdit` methods) | **None** — the controller class itself has no direct test; the E2E tests exercise it indirectly through the popup rename in `CanvasTests` |

---

## Findings

**1. SHOULD-FIX — `DefinitionPartController.NewObject_Execute` lacks the `Definition(ObjectSpace) == null` guard that both sibling handlers have.**
File: `src/XafStateless.Module/Controllers/DefinitionPartController.cs:57-60`
```csharp
void NewObject_Execute(object? sender, SingleChoiceActionExecuteEventArgs e)
{
    if (e.ShowViewParameters.CreatedView is DetailView view && view.ObjectSpace == ObjectSpace) AsPopup(Application, e.ShowViewParameters);
}
```
`NewObject_ObjectCreating` (line 52) and `Open_CustomProcessSelectedItem` (line 64) both begin with `if (Definition(ObjectSpace) == null) return;`. `NewObject_Execute` does not. In a nested ListView of a `Parts` type that is **not** on a definition's object space and runs in master-detail mode (`EditView != null`), `NewObjectViewController.CreateObjectSpace` returns `View.ObjectSpace` (XafApplication.cs:2161-2172 `ShowDetailViewFrom` returns false; the `View.ObjectSpace.Owner == View` check at NewObjectViewController.cs `CreateObjectSpace` is false for a nested list). The object is created in the same OS, the CreatedView is non-root on that OS, `view.ObjectSpace == ObjectSpace` is true, and `AsPopup` fires. `AsPopup` then evaluates `Definition(view.ObjectSpace)?.State != DefinitionState.Draft` — `Definition` returns null (the OS owner is not a definition DetailView), `null?.State` is null, `null != Draft` is true — and sets `AllowEdit["NotDraft"] = false` and `AllowDelete["NotDraft"] = false`. The user clicks New, a modal popup opens **read-only**, and the master-detail pane is bypassed. The concrete input: any host with a master-detail nested list of `WorkflowState`/`WorkflowTransition`/`WorkflowEffect`/`WorkflowRuleSet`/`WorkflowRuleParam`/`WorkflowRule` under a non-`WorkflowDefinition` parent.
Fix: add the same guard — `if (Definition(ObjectSpace) == null) return;` as the first line of `NewObject_Execute`.
VERIFIED (by source trace through `NewObjectViewController.CreateObjectSpace`, `ShowDetailViewFrom`, `GetObjectSpaceToShowDetailViewFrom`, and `AsPopup`; not executed).

**2. SHOULD-FIX — `Canvas.razor.Guarded` lets a `JSException` propagate when `canvas != null`.**
File: `src/XafStateless.Blazor/Canvas.razor:130-135`
```csharp
catch (JSException) when (canvas == null) { failed = true; StateHasChanged(); }
catch (Exception ex) when (ex is JSDisconnectedException or TaskCanceledException or ObjectDisposedException) { }
```
The `when (canvas == null)` filter means a `JSException` from `canvas.InvokeVoidAsync("render", …)`, `("zoom", …)`, `("fit", …)`, or `InvokeAsync<int[]>("freeSpot")` — i.e., any JavaScript error inside canvas.js after successful import — matches neither catch and propagates out of `OnAfterRenderAsync` or the toolbar button handler. In Blazor Server this surfaces as an unhandled circuit error. The existing `Diagram.razor:97-103` catches `JSException` unconditionally for the same reason. The server-side edge filter in `CanvasViewItem.Update()` (CanvasViewItem.cs:89-91) prevents the most likely JS error (edge referencing a missing node), but any other JS bug — a malformed coordinate, a DOM race — takes the circuit down with it.
Fix: drop the `when (canvas == null)` filter, or add a catch for `JSException` when `canvas != null` that logs and shows a message rather than propagating.
VERIFIED (by code inspection of the catch filters; not executed).

**3. ACCEPTED-RISK — `AsPopup` treats a null definition as non-Draft.**
File: `src/XafStateless.Module/Controllers/DefinitionPartController.cs:79`
```csharp
if (Definition(view.ObjectSpace)?.State != DefinitionState.Draft)
```
When `Definition(view.ObjectSpace)` returns null (OS not owned by a definition DetailView), `null?.State != DefinitionState.Draft` evaluates to true and the popup is forced read-only. After Finding 1 is fixed this is unreachable from the controller's own paths, but `Show` is `public static` and a host calling it with a non-definition source view would get a read-only popup with no explanation. An explicit `def != null && def.State != DefinitionState.Draft` would be clearer.
VERIFIED (by code inspection).

**4. ACCEPTED-RISK — `CanvasViewItem.Edit` shows raw `ex.Message` for all exceptions.**
File: `src/XafStateless.Blazor/CanvasViewItem.cs:124-128`
```csharp
catch (Exception ex)
{
    application!.ShowViewStrategy.ShowMessage(ex.Message, InformationType.Error);
    return null;
}
```
`DefinitionEdit` throws `UserFriendlyException` with clean messages, but an unexpected exception (e.g., `ObjectDisposedException` from a raced disposal, or an EF exception) would show its raw `.Message` — potentially internal details — in the UI. The user triggering the call is the one who sees it, so this is not a cross-user disclosure. Not blocking.
ASSUMPTION (no test exercises the catch path with a non-user-friendly exception).

**5. ACCEPTED-RISK — No test covers Pointer Events outside Chromium, and no test covers the module import URL in a sub-path deployment.**
File: `tests/XafStateless.E2E/CanvasScriptTests.cs`, `tests/XafStateless.E2E/CanvasTests.cs`
All E2E and script tests run in Playwright Chromium. Plan assumption A7 (Pointer Events behave identically in Edge/Chrome) has no test. The canvas script URL `"./_content/XafStateless.Blazor/canvas.js?v=…"` (Canvas.razor:73) is relative; it is only exercised at the demo's root URL. A host deployed under a path base with a differing `<base href>` could get a 404 on the module import, which `Guarded` would catch (canvas == null → `failed = true`) and show the "script could not be loaded" message — degraded but not broken.
ASSUMPTION (no test exists for either).

---

BLOCKING: 0, SHOULD-FIX: 2, ACCEPTED-RISK: 3
exit code 0, 6.3 minutes, run dir C:\Users\marti\AppData\Local\Temp\vibe-runs\round-1-implementation-out-20261220-142321
