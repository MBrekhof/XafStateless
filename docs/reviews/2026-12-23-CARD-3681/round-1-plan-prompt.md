# CARD-3681 round 1 (plan): Start and Fire must respect Write criteria

REVIEW ONLY. Do not change any file, run no state-changing git command, start no process and run no build.
Never open appsettings.Development.json or appsettings.Local.json.

## What is reviewed

- The plan docs/plans/2026-12-23-card-3681-write-check.md in C:\Projects\XafStateless. No code is written for it yet.
- The code it changes: src/XafStateless.Module/Services/WorkflowRuntime.cs (Load, line 214 and on; the check is line 235),
  src/XafStateless.Module/Controllers/SubjectWorkflowController.cs (Refill), and src/XafStateless.Module/Services/ReadJudge.cs
  (new, uncommitted, from CARD-3673, under its own review: judge only what this plan adds to it).
- What the repo is: an EF Core workflow module for DevExpress XAF, shipped as NuGet packages to XAF hosts. Users start
  workflows on records and fire transitions; Write on the record is the gate.
- DevExpress 26.2 sources: C:\Program Files\DevExpress 26.2\Components\Sources. Relevant:
  DevExpress.ExpressApp\DevExpress.ExpressApp.Security\SecurityStrategy (SelectDataSecurity.cs, SecurityStrategy.cs,
  IsGrantedExtensions.cs, PermissionPolicy\PermissionRequestProcessor.cs, PermissionPolicy\SelectCriteriaProcessor.cs,
  PermissionPolicy\AutoAssociationSelectCriteriaProcessor.cs).

## Earlier rounds

None for this card. The related card's rounds are in docs/reviews/2026-12-22-CARD-3673.

## Accepted for now, do not report (unless this plan makes one worse; then say how)

- Reading in notifications: CARD-3673.
- The DevExpress faults themselves: CARD-3675 and CARD-3676.
- Middle Tier is unsupported: CARD-2810.

## Scope

The plan, and whether it closes the hole without opening another. Not wanted: style, naming, praise, features deferred to
later cards. An empty findings list is the right answer when the plan is sound; do not pad.

## Questions

1. For each finding of earlier rounds: FIXED / NOT FIXED / OBSOLETE. (No earlier rounds: answer none.)
2. Does PermissionRequestProcessor.GetObjectCriteria(type, Write), merged over roles, give the same answer as
   CanWrite(space, record) does role by role when no reference is unreadable? Name a role setup where they differ, in either
   direction (several roles, member-only Write grants, deny rows, the policies AllowAll, ReadOnlyAll and DenyAll, inherited
   types, associations, RolesMergingMode).
3. Is the way to reach that processor (step 3) sound for every SecurityStrategy a host can configure in 26.2, including
   multi-tenancy and the verbose logger subclass? Does the fallback to CanWrite reopen the hole anywhere common?
4. Which other checks in src decide with in-memory criteria on a secured record and have the same fault?
5. Does judging the saved record instead of the one in the view let anything through, or refuse anything, that matters?
6. Every ASSUMPTION the plan depends on: name the test (existing or listed) that proves it, or say none exists.

## Finding format

Per finding: severity (BLOCKING: a leak, data loss, more open than the spec, injection, or a wrong claim the plan rests on;
SHOULD-FIX; ACCEPTED-RISK), file and line, the concrete input that goes wrong, a fix, and VERIFIED or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
