# CARD-3673 round 2 (implementation): decisions

- Reviewer: in-session Anthropic subagent (session model Claude Opus 5.6).
- Wall time 7.0 minutes, 41 tool calls, 298,155 tokens in total (no input/output split given); not priced by the tool.
- Counts: BLOCKING 1, SHOULD-FIX 2, ACCEPTED-RISK 2. Round 1: all FIXED or OBSOLETE; the rejection of B1 was confirmed.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| F1 stored lists, alternate keys, complex properties and collections are not checked for a calculated member | TAKEN | Reproduced for a stored list of strings: the denied value stayed in the record. A denied collection of records turned out to be empty in the space, also with criteria DevExpress judges wrongly for a column, so that case does not leak; it is checked all the same. The check now walks EF's own model | `ReadJudge.ShowsOnlyReadable`; test `Lists_and_foreign_keys_count_for_a_calculated_member` |
| F2 a wrongly blanked value shows as 0 | TAKEN | Reproduced without prefetch. Also applied to calculated members: they mask when DevExpress blanked a column the reader may see | `ReadJudge.Blanked`; test `A_wrongly_blanked_value_masks_instead_of_showing_zero` |
| F3 the exception filter hides database failures and misses some criteria errors | TAKEN | An error with a database, timeout or cancellation cause goes through, everything else masks. An exhausted connection pool has no such cause and still masks (named in the code) | `ReadJudge.FromDatabase`; test `A_database_failure_is_no_judgement` |
| F4 an empty denied reference shows as empty | ACCEPTED | One bit; masking would hit every reader without a right on users. Documented | docs/integrating.md |
| F5 a declared foreign key masks calculated members for a role with member grants only | ACCEPTED | The value really is in the record. Documented | docs/integrating.md; same test, row `BuyerId` |
| Hardening: a type without key members | TAKEN | One line | `ReadJudge.Fits` |

Added from the plan review of CARD-3681 (finding B1 there): a record that lives in an additional object space is judged in
that space, with that context's security switch. Test `A_record_of_an_additional_object_space_is_judged_there`.

Tests after the changes: Module 445, Engine 59, all passing.
