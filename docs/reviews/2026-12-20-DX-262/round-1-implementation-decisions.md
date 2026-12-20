# DX-262 (CARD-3652) round 1 (implementation): decisions

- Reviewer: Mistral Vibe, session `5945d611-0daf-dcc2-0858-51390901209f` (the export does not name the model)
- Wall time 5.8 min, 25 steps
- Tokens: 2,026,729 input (1,912,832 cached), 47,935 output
- Cost: not priced by the tool
- Failed runs: 0

**Counts:** B/S/A = 0/0/1. No earlier rounds.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| A1: with prefetch, a role that reads the instance but not its definition no longer gets locked editors disabled (26.2 nulls `Instance.Definition`, `Locks` falls through to its default) | ACCEPTED-RISK | Read in `StateLockAppearanceController.Locks`: the pattern needs a non-null `Definition`. Display only: `StateLockGuard` reads the locks with raw SQL and still refuses the save. The reviewer is wrong that the module's own grants always pair the two: `GrantRequesterRows`/`GrantAssigneeRows` without `GrantParticipant` give no definition read. Not reproduced in a test | CARD-3654 (Backlog) |

Assumptions the reviewer listed without an isolating test:
- Foreign keys of tracked entities are not cleared by 26.2: covered by
  `Saving_a_request_keeps_the_references_its_editor_cannot_read`, whose `EditorNoBuyer` cases deny the member itself.
- A member deny on the subject's reference member still masks a readable named record: rests on member denies not
  depending on the target, which 26.2 does not change. No test.

Fixed after the last review: nothing.
