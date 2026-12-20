# CARD-3657 + CARD-3658 round 1 (implementation): two scenarios, and Start workflow shows its list

REVIEW ONLY. Do not change any file, run no state-changing git command, start no process and run no build.
Never open `appsettings.Development.json` or `appsettings.Local.json`.

## What is reviewed

- Repo `C:\Projects\XafStateless`, uncommitted working tree against `master` (84ed63d).
- Diff, new files included: `docs/reviews/2026-12-20-CARD-3657/round-1-implementation.diff`.
- Key files: `docs/scenarios/create-a-workflow.md`, `docs/scenarios/modify-a-workflow.md`,
  `tests/XafStateless.E2E/ScenarioTests.cs`, `CanvasTest.cs`, `DemoTest.cs`,
  `src/XafStateless.Module/Controllers/SubjectWorkflowController.cs`; existing: `src/XafStateless.Blazor/Canvas.razor`,
  `wwwroot/canvas.js`, `src/XafStateless.Module/Services/DefinitionEdit.cs`, `DefinitionService.cs`, `Controllers/DefinitionController.cs`.
- DevExpress 26.2.3 sources: `C:\Program Files\DevExpress 26.2\Components\Sources\DevExpress.ExpressApp`.

## The design

- CARD-3657: two pages that walk an end user through the demo: create a workflow, then modify it. One browser test follows the
  same steps and takes the pictures. The canvas gestures moved from `CanvasTests` to a shared base class `CanvasTest`.
- CARD-3658 (found by that test): Start workflow ran the first published workflow by name on a click when there were several.
  It now has `ShowItemsOnClick = true`, as Transition already had, so it always opens its list.

Evidence: solution builds; on a fresh database `ScenarioTests`, `CanvasTests` and `DesignerJourneyTests` 8/8. No earlier rounds.

## Accepted for now, do not report (unless this change makes one worse; then say how)

- With one published workflow, Start now takes two clicks.
- The pictures are copied to `docs/screenshots` by hand.
- The test needs a database without a `quick-approval` workflow.

## Scope

The diff, and existing code whose behaviour it changes. Not wanted: style, naming, praise, features deferred to later cards.
An empty findings list is the right answer when the change is sound; do not pad.

## Questions

1. (No earlier rounds.) Does every statement in the two pages match the code (which button saves, what is stored when, what turns
   red and why, one draft at a time, Delete, what a running request does after Publish)? Name each one that is wrong.
2. Is there a step in a page that the test does not do, or does differently, so that a reader can get stuck?
3. Is there another action in `src` that runs its first item on a click although several items mean different things?
4. Every ASSUMPTION the change depends on: name the test that proves it, or say none exists.

## Format

Per finding: BLOCKING (a leak, data loss, or a wrong claim the design rests on), SHOULD-FIX or ACCEPTED-RISK; file and line; the
concrete input that goes wrong; a fix; VERIFIED or ASSUMPTION. Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
