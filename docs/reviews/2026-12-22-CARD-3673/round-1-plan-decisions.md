# CARD-3673 round 1 (plan): decisions

- Reviewer: in-session Anthropic subagent (Plan agent, session model Claude Opus 5.6). Mistral Vibe was tried first and
  refused after 0.2 minutes: its monthly allowance is used up until 2027-01-01. No review came from that run.
- Wall time 6.4 minutes, 35 tool calls, 249,269 tokens in total (no input/output split given); not priced by the tool.
- Counts: BLOCKING 3, SHOULD-FIX 3, ACCEPTED-RISK 0. No earlier rounds.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| B1 merged criteria say yes where no single role does | REJECTED | The mechanism is as described (`JoinOperatorResultsCache.GetCriteria`), but not its premise that this is masked today. Run with the reviewer's two roles (and with a type grant instead of criteria): the user loads the record in the application with the name visible, and `CanRead` says yes. It is how DevExpress adds up roles, not a leak of ours | test `Two_roles_add_up_as_they_do_in_the_application` |
| B2 a member that no longer exists shows | TAKEN | Checked `SelectCriteriaProcessor.GetMemberCriteriaCore`: null for an unknown member | plan 1.2; test `A_member_that_no_longer_exists_masks` |
| B3 a denied 0, false or null shows through a calculated member | TAKEN | Checked `SecurityStateManager.SetSecuredObjectDefaultValue`: a blanked scalar is in `SecuredKeyValuePairs` | plan 2; test `A_calculated_member_does_not_show_a_denied_default_value` |
| S1 keys and lists mask every calculated member | TAKEN | Checked `GetDenySecurityProperties`: keys are never blanked | plan 2; test `A_role_with_only_member_grants_sees_a_calculated_member` |
| S2 criteria SQL cannot express throw | TAKEN | The mask is the safe answer; `Render` must not fail a whole mail for one permission. Run: the error arrives wrapped in a `TargetInvocationException` | plan 1.5; test `Criteria_the_database_cannot_judge_mask` |
| S3 nothing measured with reference mode AllMembers | TAKEN | The demo sets it; the matrix runs in both modes | tests |

Remaining assumptions, from question 8: soft-deleted related records and composite keys in the count stay untested (the
snapshot path refuses composite keys; the query filter applies to every query on the context, secured or not).
