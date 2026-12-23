# CARD-3681 round 2 (implementation): decisions

- Reviewer: agy, model gemini-4-neon-high.
- Wall time 6.8 minutes. Tokens: 183,232 input, 48,558 output (41,338 of them thinking), 1,847,719 cache reads.
- Counts: BLOCKING 0, SHOULD-FIX 3, ACCEPTED-RISK 0.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 a host's processor derived from DevExpress's own is passed over; only its criteria are read | TAKEN | It could open what the host denies. Only DevExpress's two exact types are read, as DevExpress does itself; any other is asked through `CanWrite` | `PermissionJudge.MayWrite`; test `A_hosts_own_processor_decides` |
| 2 Start is hidden for a new subject that lives in an additional object space | TAKEN | The question whether a record is new goes to the space that holds it. Only the button asks this way; the runtime still refuses a record that is not saved | `MayWrite(record, orNew)`; test `A_new_subject_keeps_start` |
| 3 the case without an SQL form used a member that does not exist; the planned test for a new subject was missing | TAKEN | The round 1 decisions said that test was added; it was not. Both are there now, and the member that does not exist stays as its own case | `Other_grants`, `A_new_subject_keeps_start` |

The button itself (`SubjectWorkflowController.Refill`) has no test: the tests ask the judge the question the button asks.
