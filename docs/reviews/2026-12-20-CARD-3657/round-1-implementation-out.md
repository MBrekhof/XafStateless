Review complete. All claims checked against the code (validator, `DefinitionEdit`/`DefinitionService`/`DefinitionController`, `DefinitionGuard`, `canvas.js`/`Canvas.razor`/`CanvasViewItem`, runtime, demo `Updater`) and against what `ScenarioTests`/`CanvasTests`/`DefinitionServiceTests` actually assert.

## Q1 — Do the pages' statements match the code?

Yes, with one caveat. Verified statement by statement:

- **Which button saves / what is stored when** — create §2 "Nothing is stored until you save, publish or run a dry run": correct. Canvas and popup edits land in the view's object space only (`DefinitionEdit` commits nothing; `DefinitionPartController.AsPopup` sets `SaveOnAccept = false`, accept button captioned "Close"). Dry run saves (`DefinitionController.DryRun_Execute` calls `WorkflowCommand.Save` before simulating; "starts nothing" holds — `DryRun` takes no subject). Publish saves then publishes.
- **First step is initial** — correct: `DefinitionEdit.AddState` sets `InitialStateKey` when empty.
- **Rejected "lands under Approved"** — correct: `freeSpot()` puts a new node right of the selected step and steps down while taken; with Review selected, Approved occupies that spot, so Rejected lands below it.
- **What turns red and why** — correct. Findings → `StateProblems` → `.node.problem` (dashed `#c62828`, `Canvas.razor`). In create §2 all four steps miss connections (draft "no way out"; the rest "unreachable"). In modify §3 exactly two turn red: Finance ("has no way out") and Approved ("unreachable" — `WorkflowValidator` BFS from initial no longer reaches it); Review/Draft/Rejected stay clean because Review can still finish via Rejected. "Publish is grey until both are fixed" matches (`Enabled["Valid"]`).
- **One draft at a time / Delete** — correct: `NewDraft` throws if a draft exists (plus a unique index); `AllowDelete["NotDraft"]` and `DefinitionGuard` refuse deleting anything non-Draft, so deleting the draft leaves v1 Published.
- **Running request after Publish** — correct: the instance pins `Definition` (fixed once set, `DefinitionGuard.CheckInstances`); modify §6.1's "goes straight to Approved" is exactly what `ScenarioTests` asserts for Office chairs after v2 is published.
- **Tooltip on grey Publish** — code sets `ToolTip = "Fix first: {first message}"` (`DefinitionController.Show`); matches, though no test hovers it.
- Caveat (not wrong as written): create §3's "The new arrow is called 'Next'" holds only in the page's order — each arrow is renamed before the next is drawn from the same step. `CanvasTests` shows the alternative: a second unnamed arrow from the same step is "Next 2". A reader who connects Review→Rejected before Review→Approved will see "Next 2", not "Next".

## Q2 — Steps the test does not do or does differently

No step gets a reader stuck. Three differences, all benign:

- Create §5.4 (decide Office chairs' task) is deliberately not done by the test; the page's own note tells scenario-2 readers to skip it, and modify §6.1 performs the same gesture.
- Modify §4: the test clicks **Zoom out before** the drags; the page mentions the **−** button only afterwards, as optional. A reader who drags first can drop a step partly outside the visible canvas (pointer capture still reports the move) and recovers with **Fit**, which the page names in the same sentence.
- The test clicks **Fit** in create where the page never mentions it; the default positions are visible without it, so nothing is missing for the reader.

## Q3 — Another action that runs its first item on a click?

No. The only `SingleChoiceAction`s in `src` are Start workflow (now fixed), Transition and Decide — all three have `ShowItemsOnClick = true`. Everything else is a `SimpleAction`/`PopupWindowShowAction` (New version, Validate, Publish, Dry run, Open task) with no items. `DefinitionPartController` piggybacks on XAF's own New action, which is not defined in `src` and has one creatable type per list.

## Q4 — Assumptions and the test that proves each

| Assumption | Proving test |
|---|---|
| First added step is initial | `CanvasTests` ("Step Draft, Manual, initial step"); `ScenarioTests` dry run starts at draft |
| V2 has the same steps | `DefinitionServiceTests.NewDraft_copies_published_deeply`; `ScenarioTests.Modify` |
| V2 has the same steps **in the same places** | **None.** `NewDraft` copies `CanvasX/CanvasY`, but no test mentions them; the deep-copy test compares via `DefinitionMapper.ToDef`, which has no canvas fields |
| Running requests unaffected by Publish | `ScenarioTests.Modify` §6.1 (Office chairs straight to Approved on v1) |
| Start always opens its list (CARD-3658) | `ScenarioTests`/`DesignerJourneyTests` — the demo seeds a **published** `purchase-request`, which sorts before `quick-approval`, so the menu genuinely has several items and `Choose` picks from it. One-item case: accepted, untested |
| One draft at a time | `DefinitionServiceTests` (second draft with same name refused at commit); the `NewDraft` guard message itself untested |
| Delete draft leaves v1 in use | `DefinitionServiceTests` (`Refused(published, os.Delete)`) + `DefinitionGuard`; no E2E |
| Empty passwords | `Updater` (`EmptyPassword`) + `LogIn` (tests log in without filling a password) |
| Nothing stored until save/publish/dry run | **None** (code only) |
| Dry run saves the draft | **None** isolates it (Publish would save anyway; code: `DryRun_Execute`) |
| Tooltip names the first problem | **None** (code only; hover on a disabled button untested) |
| Modify §3: **Approved** turns red (page text + screenshot caption) | **None** — the test asserts only Finance red + Publish disabled; Approved's redness rests on the validator's "unreachable" rule |
| "Close the tab without saving" returns to last saved state | **None** (XAF close prompt; consistent with `DefinitionPartController`'s contract) |
| Create §5.4 "Ordered is checked" on the v1 path | Proven only on the v2 path (Projector); v1's Ordered arrival untested (same copied effect) |

## Findings

- **ACCEPTED-RISK** — `tests/XafStateless.E2E/ScenarioTests.cs:8-9` — the comment "Needs a database without a quick-approval workflow" understates the precondition. Concrete input: a database where `quick-approval` was deleted but an earlier run's "Office chairs" request (or an open task for it) remains — `OpenRequest`/`OpenTask` click exact-title gridcell/`Row` locators that then match several rows and fail with a Playwright strict-mode violation, not a clear precondition error. Fix: change the comment to "a fresh database". VERIFIED (locator strictness and the unfiltered `ClickAsync` calls in `DemoTest.OpenRequest`/`OpenTask`).

No blocking or should-fix findings: every factual claim in the two pages matches the code, the test follows the pages step for step, and the CARD-3658 fix is exercised against a real multi-item menu.

BLOCKING: 0, SHOULD-FIX: 0, ACCEPTED-RISK: 1
exit code 0, 4.6 minutes, run dir C:\Users\marti\AppData\Local\Temp\vibe-runs\round-1-implementation-out-20261220-152121
