# CARD-3680, round 3 (Send email): decisions

Reviewer: Gemini (gemini-4-neon-high), on the uncommitted code of part 2. BLOCKING 2, SHOULD-FIX 5, ACCEPTED-RISK 3. The fixes were
not reviewed again. For findings 1, 3, 4, 5, 6 and 10 a test failed without the fix.

| # | Finding | Decision |
|---|---|---|
| 1 | `WorkflowCommand.SpaceFor` takes the non-secured space of a secured host for a secured one | Accepted: it asks `PermissionJudge.IsSecured` |
| 2 | The guide tells a host that uses neither effect to skip the schema update; step 1 misses two columns | Accepted, both corrected |
| 3 | The same mistake at five other places | Partly. `Load` and `TryAgain` now accept such a space without a strategy, as step 6 says. A strategy given with such a space still decides: the judge asks the database, so its answer is right there, and refusing would break a host that works today. For the same reason `PermissionJudge.Owner` and `MayStart` stay. A record that only a non-secured additional space holds no longer counts as visible to a user (`Holds`) |
| 4 | A mail to an outside address can hold a number the database has yet to generate | Accepted: read when the mail is sent. In the test the value was empty or 0, not EF's negative number. Other values of such a new record are kept as they were at that moment |
| 5 | `{` in the subject and `}` in the text make a placeholder together | Accepted: each text on its own |
| 6 | A record deleted between two looks gives a mail of asterisks | Accepted: one look for the check and the text |
| 7 | Tests that prove too little, branches without a test | Added: the text of that moment, the pauses, a deleted record, released fields that are hidden or unknown. The others are left |
| 8 | During one count the user's own space counts as not secured | Not changed: it needs a render from inside that query |
| 9 | A role renamed only in case after publishing skips its users | Not changed: nothing leaks, and the list gives the reason |
| 10 | An address may hold a Unicode line separator | Accepted: refused, as in the subject line |

Found by the browser test, not by the review: the Background work list sorted by subject, so after some dozens of rows today's failures
were pages away. It now shows the newest first.
