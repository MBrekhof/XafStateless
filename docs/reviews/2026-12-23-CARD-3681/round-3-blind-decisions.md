# CARD-3681 round 3 (blind): decisions

- Reviewer: agy, model gemini-4-neon-high, told not to open the plan or the earlier rounds.
- Wall time 10.5 minutes. Tokens: 260,977 input, 66,813 output (56,041 of them thinking), 5,098,409 cache reads.
- Counts: BLOCKING 1, SHOULD-FIX 3, ACCEPTED-RISK 1.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 a host's own processor for `PermissionRequest`, or its own permissions object, is passed over | TAKEN, and widened | Same family as round 2 finding 1. The strategy's virtual `IsGranted` was a third way past it, which no round named. All steps between `CanWrite` and the criteria are now compared with DevExpress's own types. Writing: a host's own check decides alone, as before this card. Reading had the same gap since CARD-3673: there the criteria and the host must both say yes | `PermissionJudge.IsDevExpressOwn`; test `A_hosts_own_check_decides` (three places; each check removed in turn fails its case) |
| 2 a value the criteria cannot take (division by zero, text that is no number) throws, also when the detail view opens | TAKEN | It fails on every try, so it counts as criteria that cannot be judged: no. SQL Server error numbers only, as `LostRace` does | `PermissionJudge.FromDatabase`; test case `sql-error` (division by zero; the other numbers have no test) |
| 3a a host's criteria patcher runs while the switch is off | ACCEPTED | As in CARD-3673 round 3, finding 6 | |
| 3b records of a query still being read keep values the user may not see | NOT TAKEN: does not happen | DevExpress empties a record when the caller takes it from the query (`EnumeratorDecorator.Current`), so none waits while a check runs. Tried with and without prefetch | test `A_check_inside_a_running_query_unmasks_nothing` |
| 4 nothing tests the Start button's own rule | TAKEN | The rule is a method of its own now, and tests call it. The button on the screen is still not tested | `SubjectWorkflowController.MayStart`; tests `The_start_button_agrees_with_the_runtime`, `A_new_subject_keeps_start` |
| 5 blank criteria; a type with a non-public constructor; a strategy without permissions to ask; broken criteria on an associated type | TAKEN, except the last | One word each. The last one throws in `CanWrite` as well, as before this card | `PermissionJudge`; test case `blank` (the constructor and the strategy have no test) |

The fixes made after this round were not reviewed again.
