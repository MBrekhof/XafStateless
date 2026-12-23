# CARD-3681 round 3 (blind): who may start a workflow or fire a transition

REVIEW ONLY. Do not change any file, run no state-changing git command, start no process and run no build or test.
Never open appsettings.Development.json or appsettings.Local.json.
This is a blind round: do not open the other files in docs/reviews/2026-12-23-CARD-3681 or docs/reviews/2026-12-22-CARD-3673,
nor docs/plans/2026-12-23-card-3681-write-check.md.

## What is reviewed

- Repo C:\Projects\XafStateless, uncommitted working tree against master 1053d47.
- Diff: docs/reviews/2026-12-23-CARD-3681/round-3-blind.diff.
- Key files: src/XafStateless.Module/Services/PermissionJudge.cs (was ReadJudge.cs), src/XafStateless.Module/Services/WorkflowRuntime.cs
  (method Load), src/XafStateless.Module/Controllers/SubjectWorkflowController.cs (method Refill),
  tests/XafStateless.Module.Tests/NotificationRenderTests.WriteCriteria.cs, docs/integrating.md.
- What the repo is: an EF Core workflow module for DevExpress XAF, shipped as NuGet packages to XAF hosts.
- DevExpress 26.2 sources: C:\Program Files\DevExpress 26.2\Components\Sources.

## The problem

Start and Fire require Write on the subject. Since DevExpress 26.1.7, security.CanWrite(space, record) judges object criteria
in memory on a record in which a reference the user may not read is empty, so criteria such as
Not([Buyer.ID] = CurrentUserId()) get the wrong answer, both ways. The change lets the database judge the criteria instead.

## Accepted, do not report (unless this change makes one worse; then say how)

- Saving the record itself is judged by DevExpress, with its own fault: CARD-3675 and CARD-3676. Middle Tier is unsupported.
- Criteria of one role without an SQL form refuse what another role grants by criteria; Write on one member is enough (both
  documented).
- Task decisions are authorized by role or assignee, not by Write.

## Scope

The diff. Not wanted: style, naming, praise, later features. An empty findings list is the right answer when the change is
sound; do not pad.

## Questions

1. Is there an input for which a user can start or fire although their permissions, judged on the saved record, deny Write?
2. Is there a common setup in which a user who may write is refused, or the Start button is hidden from them?
3. Can the security switch stay off, or be off while something other than the count runs?
4. Can one odd permission, record or type make Start, Fire, Available or opening the detail view throw?
5. Did any answer of MayRead change?
6. Do the tests prove what their names say? Which would still pass with the fix removed?
7. Every ASSUMPTION the change depends on: name the test that proves it, or say none exists.

## Finding format

Per finding: severity (BLOCKING: a leak, data loss, more open than the spec, injection, or a wrong claim the change rests on;
SHOULD-FIX; ACCEPTED-RISK), file and line, the concrete input that goes wrong, a fix, and VERIFIED or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
