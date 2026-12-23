# CARD-3673 round 3 (blind): decisions

- Reviewer: agy, model gemini-4-neon-high (Martin named agy for second opinions on 2026-12-23); told not to open the
  earlier rounds.
- Wall time 11.3 minutes. Tokens: 278,813 input, 69,463 output (57,658 of them thinking), 5,180,619 cache reads.
- Counts: BLOCKING 2, SHOULD-FIX 3, ACCEPTED-RISK 1.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 the cache compares records with their own `Equals` | TAKEN | An entity that compares by value could take another record's answer | `ReadJudge.judged`, by reference |
| 2 criteria that name a fixed record (`##EFObject#...#`) make the whole render throw | TAKEN | XAF's criteria editor writes these, so it is common. DevExpress loads the record as the user (null when unreadable, so the comparison is wrong). Here it becomes a stand-in with only the key, which is all EF compares; nothing is loaded. Criteria that cannot be parsed mask | `ReadJudge.Lexer`; test `Criteria_that_name_a_record_are_judged` |
| 3 a wrongly emptied reference shows as empty in a calculated member | TAKEN | Same rule as for columns | `ReadJudge.ShowsOnlyReadable`; test `A_wrongly_emptied_reference_masks_a_calculated_member` |
| 4 `Render` never reaches records of an additional object space; a disposed one throws | TAKEN | The test now goes through `Render` | `WorkflowNotifications.Holds`, `ReadJudge.Owner` |
| 5 a mapped member that is not public masks calculated members, for administrators as well; a write-only navigation throws | TAKEN | DevExpress is asked for a member XAF does not know: no, except to an administrator | `ReadJudge.MayRead`, `ShowsOnlyReadable` |
| 6 a host's own criteria patcher or interceptor runs while the switch is off | ACCEPTED | Only for that one count, and only code of the host itself | |

Tests after the changes: Module 454, all passing. The fixes made after this round were not reviewed again; the tests above
pin findings 2, 3 and 4. Findings 1 and 5 have no test of their own.
