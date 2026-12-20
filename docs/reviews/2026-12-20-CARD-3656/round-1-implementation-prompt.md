# CARD-3656 round 1 (implementation): graphical designer for workflow definitions

REVIEW ONLY. Do not change any file, run no state-changing git command, start no process and run no build.
Never open `appsettings.Development.json` or `appsettings.Local.json`.

## What is reviewed

- Repo `C:\Projects\XafStateless`, uncommitted working tree against `master` (1992d3d).
- Diff, new files included: `docs/reviews/2026-12-20-CARD-3656/round-1-implementation.diff`.
- Key files: `src/XafStateless.Module/Services/DefinitionEdit.cs`, `src/XafStateless.Module/Controllers/DefinitionPartController.cs`,
  `DefinitionReferenceController.cs`, `src/XafStateless.Blazor/CanvasViewItem.cs`, `Canvas.razor`, `CanvasModel.cs`,
  `wwwroot/canvas.js`; existing: `DefinitionGuard.cs`, `DefinitionController.cs`, `DefinitionService.cs`, `WorkflowValidator.cs`.
- DevExpress 26.2.3 sources: `C:\Program Files\DevExpress 26.2\Components\Sources\DevExpress.ExpressApp`.

## The design

`docs/plans/2026-12-20-card-3656-graphical-designer.md`. Its "Status" paragraph and the section "Corrections after the check"
override everything below them. In short: a canvas on the definition's Design tab (our own HTML/SVG, no library); the server owns
the data, the browser reports one call per finished gesture; every edit goes to the entities in the definition view's object
space, uncommitted; states, transitions, effects and rule sets open in a popup (a non-root view on that same object space) from
the lists and from the canvas, with Close and no Cancel; a renamed or deleted state takes its transitions along.

The plan text was written by an earlier run of the same reviewer tool; there are no earlier review rounds.

Evidence: solution builds; Module tests 353/353; on fresh databases `DesignerJourneyTests` 3/3, `CanvasTests` 2/2,
`DefinitionPartTests` 1/1; `CanvasScriptTests` 4/4 on a blank page.

## Accepted for now, do not report (unless this change makes one worse; then say how)

- No undo, no Cancel in the popup, no minimap or auto-arrange button, one selection at a time.
- Long arrows may pass behind a step: the user can move the step.
- Connecting steps needs a mouse or pen; by keyboard a transition is added in the Transitions list.
- The Mermaid diagram stays on the definition view.
- Two designers on one draft: the second save is refused as changed meanwhile, as before.
- Middle Tier is unsupported (CARD-2810); SQL Server only.

## Scope

The diff, and existing code whose behaviour it changes. Not wanted: style, naming, praise, features deferred to later cards.
An empty findings list is the right answer when the change is sound; do not pad.

## Questions

1. (No earlier rounds.) Can a call from the browser (`Canvas.razor`, `[JSInvokable]`) change or show anything the user could not
   change or see in the forms: another definition's parts, a Published or Retired definition, a definition the user may only read?
2. `DefinitionPartController` replaces XAF's own New and row-click handling on nested lists. Is there a list, view or object space
   where it applies wrongly, leaks or disposes an object space that is still used, or leaves XAF's popup in a state where an
   edit is lost or committed by accident? Trace `NewObjectViewController`, `ListViewProcessCurrentObjectController`,
   `DialogController` and closing a non-root view in the 26.2.3 source.
3. `DefinitionEdit.Renamed`, `Deleted`, `Delete`: is there a sequence of form and canvas edits (duplicate keys, unsaved and saved
   parts, rename then delete, rollback, Refresh) after which transitions or the initial state are lost or attached to the wrong
   state without the validator reporting it, or after which Save fails?
4. The canvas component's lifetime: tabs render on demand, so it is created and disposed when the user switches tabs. Can a late
   JS call, a render during import, or a disposed view item break the circuit or apply an edit to the wrong object?
5. `canvas.js`: is there a gesture or key sequence that reports a wrong edit, loses one, or leaves the canvas unusable (a lost
   pointer capture, a redraw during a drag, a key repeat, a deleted selection)?
6. Is any text from a definition put into the page as markup or into a style or attribute in a way that can run script?
7. Does the host need anything the docs (`docs/integrating.md`) do not say?
8. Every ASSUMPTION the change depends on: name the test that proves it, or say none exists.

## Finding format

Per finding: severity (BLOCKING: a leak, data loss, more open than the spec, injection, or a wrong claim the change rests
on; SHOULD-FIX; ACCEPTED-RISK), file and line, the concrete input that goes wrong, a fix, and VERIFIED or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
