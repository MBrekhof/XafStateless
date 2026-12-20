# CARD-3657 + CARD-3658 round 1 (implementation): decisions

- Reviewer: Mistral Vibe, session `0aefda32-78fc-739e-6f67-12c7c5c288cb` (the export does not name the model)
- Wall time 4.6 min, 16 steps
- Tokens: 860,062 input (798,720 cached), 37,336 output
- Cost: not priced by the tool
- Failed runs: 0

**Counts:** B/S/A = 0/0/1. No earlier rounds.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| A-1: the test needs more than "no quick-approval workflow" | TAKEN | True: the rows are found by title, so an earlier run's requests break it (seen while building the test) | comment in `ScenarioTests.cs` |

**Fixed after the last review:** that comment only.

Assumptions without a test, kept as they are: positions copied to a new version, Approved turning red in scenario 2 (both visible
in the pictures), the tooltip on a disabled Publish, and leaving the tab without saving.
