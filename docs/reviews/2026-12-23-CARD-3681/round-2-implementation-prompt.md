# CARD-3681 round 2 (implementation): the database judges the Write check of Start and Fire

REVIEW ONLY. Do not change any file, run no state-changing git command, start no process and run no build or test.
Never open appsettings.Development.json or appsettings.Local.json.

## What is reviewed

- Repo C:\Projects\XafStateless, uncommitted working tree against master 1053d47.
- Diff: docs/reviews/2026-12-23-CARD-3681/round-2-implementation.diff.
- Key files: src/XafStateless.Module/Services/PermissionJudge.cs (was ReadJudge.cs), src/XafStateless.Module/Services/WorkflowRuntime.cs
  (method Load), src/XafStateless.Module/Controllers/SubjectWorkflowController.cs (method Refill),
  tests/XafStateless.Module.Tests/NotificationRenderTests.WriteCriteria.cs, docs/integrating.md.
- Plan and its review: docs/plans/2026-12-23-card-3681-write-check.md, docs/reviews/2026-12-23-CARD-3681/round-1-plan-decisions.md.
- What the repo is: an EF Core workflow module for DevExpress XAF, shipped as NuGet packages to XAF hosts.
- DevExpress 26.2 sources: C:\Program Files\DevExpress 26.2\Components\Sources.

## The problem

Start and Fire require Write on the subject. Since DevExpress 26.1.7, security.CanWrite(space, record) judges object criteria
in memory on a record in which a reference the user may not read is empty. With Write criteria Not([Buyer.ID] = CurrentUserId())
the buyer could fire a transition on their own request. The change lets the database judge the criteria, as was done for
reading in CARD-3673.

## Measured

With the old check 17 of the new tests fail; with the new one they pass. One of those 17, the case member, failed because its
expected value was wrong, not because of the fault; it was corrected and two cases were added after it.

## Accepted, do not report (unless this change makes one worse; then say how)

- Saving the record itself is judged by DevExpress, with its own fault: CARD-3675 and CARD-3676. Middle Tier is unsupported.
- Criteria of one role without an SQL form refuse what another role grants by criteria (documented).
- Task decisions are authorized by role or assignee, not by Write.

## Scope

The diff. Not wanted: style, naming, praise, later features. An empty findings list is the right answer when the change is
sound; do not pad.

## Questions

1. Is there an input for which a user can start or fire although DevExpress's own rules, judged on the true record, deny Write?
2. Is there a common setup in which a user who may write is now refused?
3. Does MayWrite follow SelectDataSecurity.IsGranted and PermissionRequestProcessor for administrators, unsecured types,
   derived types, several roles, a role's permission policy (AllowAll, ReadOnlyAll) and GrantedInAllRoles?
4. Does the rename and the extracted Judge method change any answer of MayRead?
5. Do the Start button and the runtime agree in every case, a new unsaved subject included?
6. Do the tests prove what their names say?

## Finding format

Per finding: severity (BLOCKING: a leak, data loss, more open than the spec, injection, or a wrong claim the change rests on;
SHOULD-FIX; ACCEPTED-RISK), file and line, the concrete input that goes wrong, a fix, and VERIFIED or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
