# CARD-3673 and CARD-3681 round 4 (the fixes made after the last rounds): decisions

- Reviewer: agy, model gemini-4-neon-high. Asked for by the BPGDemo session before the release.
- Wall time 13.6 minutes. Tokens: 307,866 input, 80,080 output (66,803 of them thinking), 8,356,706 cache reads.
- Counts: BLOCKING 1, SHOULD-FIX 3, ACCEPTED-RISK 0.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 of a permission text with several criteria (a; b) only the first was judged | TAKEN | DevExpress refuses such a text; the rest was dropped without a word. In 0.7.0-dx262b (reading) and dx262c | `PermissionJudge.Fits`; test case `several`, failed before |
| 2 rendering throws when the additional space that holds the subject is closed | TAKEN for the additional space | The round 3 decisions of CARD-3673 claimed this was solved; it was not. A closed outer space is refused at the start of `Render`, and the runtime loads the subject from it first | `WorkflowNotifications.Holds`; test `A_record_of_an_additional_object_space_is_judged_there`, failed before |
| 3 a mapped member that is not public hides every calculated member from everyone but administrators | ACCEPTED, documented | It hides too much, never too little. Counting read on the type as enough would show such a member to a role with member grants only | docs/integrating.md |
| 4 a strategy without permissions to ask, together with an additional object space | ACCEPTED | Such a strategy gets the answer it got before this card | |

Still without a test: the cache comparing by reference; stand-ins with a non-public constructor; a host's own permissions
object; the SQL Server error numbers other than division by zero; the Start button on the screen.
