# CARD-3680, round 1: decisions

Reviewer: Gemini (gemini-4-neon-high), 7.5 minutes. BLOCKING 9, SHOULD-FIX 6, ACCEPTED-RISK 3. The revision was not reviewed again.
The line numbers in the review refer to the first version of the design.

| # | Finding | Decision |
|---|---|---|
| 1 | Two mails of one state finishing together: neither sees itself as the last | Gone: a Background state waits for one job only (13) |
| 2 | A mail without a recipient strands the state | Gone, as 1. Such a mail is a Failed row |
| 3 | Deleting a finished row loses the outcome | Accepted: no deletion while an instance waits for the row |
| 4 | Last attempt: runs once too often, or a late result moves an instance that has left | Accepted: exhausted rows go straight to Failed; a result counts only on a Pending row of the same attempt; `JobRunId` must match |
| 5 | Continuing through `RunDueTimers` fails on a host without the timer | Accepted: the runner does it itself, through the row's `DueUtc` |
| 6 | Role mail reaches users who may not read the record | Accepted: checked before sending, otherwise Skipped |
| 7 | Mail server errors put addresses in the visible message | Accepted: exception text goes to the log only |
| 8 | Subject line, address field and released paths not specified | Accepted: same rules for subject and text, address field must be released, exact paths, no calculated members |
| 9 | A visit identified by its time can collide | Accepted: `JobRunId` on the instance instead |
| 10 | Sign-in from a background service unproven | Already open in the design; now first in step 2, with a fallback |
| 11 | The mail button claim is wrong for a button that stays; a forgotten Kind gives no message; no mail beside a job | Accepted, all three |
| 12 | The dry run already takes outcomes | Accepted; checked in `WorkflowMachine.Fire`, so `FireOutcome` is dropped too |
| 13 | Drop mail as a waiting step, and drop the fixed address | First part accepted and put to the owner as question 1. Fixed address stays: it was asked for |
| 14 | When `AddressOf` is called | Accepted: when sending |
| 15 | Mail limits, transition form, Try again, upgrade notes | Accepted |
| 16 | Middle Tier | Documented |
| 17 | Work can run twice after a crash | Was in the design |
| 18 | A designer can copy a value into a released field | Documented |
