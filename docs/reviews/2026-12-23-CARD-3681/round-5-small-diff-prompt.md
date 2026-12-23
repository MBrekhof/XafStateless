# CARD-3681 round 5: two small fixes

REVIEW ONLY. Do not change any file, run no state-changing git command, start no process and run no build or test.
Never open appsettings.Development.json or appsettings.Local.json.

- Repo C:\Projects\XafStateless, uncommitted working tree. Diff: docs/reviews/2026-12-23-CARD-3681/round-5-small-diff.diff.
- Decisions behind it: docs/reviews/2026-12-23-CARD-3681/round-4-last-fixes-decisions.md.
- DevExpress 26.2 sources: C:\Program Files\DevExpress 26.2\Components\Sources (CriteriaParser: Win\DevExpress.Data\Filtering\grammar.cs).

Review only this diff. Questions:
1. PermissionJudge.Fits: does Single refuse any single, valid criteria text that DevExpress accepts (a trailing semicolon,
   comments, the texts DevExpress builds when it merges roles)?
2. WorkflowNotifications.Holds: does the new expression differ from IsKnownType(type, true) in any case other than a closed
   additional space? Can it throw?
3. Do the changed tests prove the two fixes?

Per finding: severity (BLOCKING, SHOULD-FIX, ACCEPTED-RISK), file and line, the concrete input, a fix, VERIFIED or ASSUMPTION.
An empty list is the right answer when the diff is sound. Be economical with tool calls.

The last line exactly: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
