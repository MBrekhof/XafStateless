# CARD-3680, round 2: decisions

Reviewer: Gemini (gemini-4-neon-high), 9.2 minutes, on the uncommitted code of part 1. BLOCKING 2, SHOULD-FIX 5. The fixes were not
reviewed again. For findings 1 to 3 a test fails when the fault is put back.

| # | Finding | Decision |
|---|---|---|
| 1 | A row done and deleted by others between a runner's look and its save is run once more | Accepted: a row is run only when the save that takes it succeeded. The wrong refusal text of Try again in the same race stays: the row is gone either way |
| 2 | After Try again the attempts count from 1, so a late result from before it passes for the new attempt | Accepted: an attempt is recognised by the `DueUtc` it gave the row, not by its number |
| 3 | Loops pile onto a row whose workflow is being continued | Accepted: such a row is taken too, and a result is saved with a `DueUtc` a minute ahead |
| 4 | The guard does not check other columns in a save that also deletes the row | Not changed: the row is gone from every view with that same save, and bringing it back is refused |
| 5 | The test for the job's own scope proves nothing | Accepted: a scoped service must be disposed after the job |
| 6 | Branches without a test | Added: a Background state as the first state and after a Decision, field locks, no result, Try again in the browser. The others are left |
| 7 | Unused: `WorkflowJobCatalog.Empty`, job names in the multi-value editor | Accepted, removed |

Found by the browser test, not by the review: `DefinitionEdit.Connect` and `AddState` attached the new part after filling it, so the
validation on screen ran one edit behind and Publish stayed disabled. An older fault (CARD-3656), fixed here.
