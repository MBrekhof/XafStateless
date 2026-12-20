# CARD-3656 round 1 (implementation): decisions

- Reviewer: Mistral Vibe, session `b2a522cd-e2d3-d8da-861d-7a4a187e024c` (the export does not name the model)
- Wall time 6.3 min, 28 steps
- Tokens: 2,864,078 input (2,730,496 cached), 62,452 output
- Cost: not priced by the tool
- Failed runs: 0

**Counts:** B/S/A = 0/2/3. No earlier rounds.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1: `NewObject_Execute` does not check that the list is on a definition; a host's own nested list of parts whose detail view shares the object space gets a read-only popup | TAKEN | Read in the code: the two sibling handlers check it, this one did not. Not reproduced: the demo has no such list, and no test pins it | `DefinitionPartController.NewObject_Execute` |
| 2: an error inside canvas.js after it loaded is not caught and breaks the circuit | TAKEN | Read in the code; `Add` called the script without the guard at all. Now caught as in `Diagram.razor`, with a message | `Canvas.razor`; `CanvasTests.The_view_survives_a_broken_script` (does not load; fails while drawing) |
| 3: `AsPopup` treats "no definition" as "not a draft" | TAKEN | One condition; `Show` is public | `DefinitionPartController.AsPopup` |
| 4: `CanvasViewItem.Edit` shows the raw message of any exception | REJECTED | Same as `DefinitionController.NewVersion_Execute`; only the designer who made the edit sees it, and hiding it would leave an edit that silently did nothing | `CanvasViewItem.Edit` |
| 5: no test outside Chromium or under a path base | ACCEPTED-RISK | Edge is Chromium; Firefox and Safari are untested. The import address is relative, which Blazor resolves against the page's base address; not run under a path base | none |

Assumptions the reviewer listed without a direct test:
- `DefinitionReferenceController`'s event wiring: `CanvasTests` renames a key in the popup, and `DefinitionPartTests` deletes a
  state in the States list and finds its transition gone. Both go through that controller only.

Fixed after the last review (not reviewed again): findings 1 to 3 above; 2 is pinned by a test, 1 and 3 are not.
