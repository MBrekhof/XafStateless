# CARD-3673 round 1 (plan): a workflow mail must not show a value its reader is denied

REVIEW ONLY. Do not change any file, run no state-changing git command, start no process and run no build.
Never open `appsettings.Development.json` or `appsettings.Local.json`.

## What is reviewed

- The plan `docs/plans/2026-12-22-card-3673-mail-member-criteria.md` in `C:\Projects\XafStateless` (master 2e621c1). No code
  is written yet.
- The code it changes: `src/XafStateless.Module/Services/WorkflowNotifications.cs` (`Render`, `Walk`, `MayRead`, `Load`).
  Its tests: `tests/XafStateless.Module.Tests/NotificationRenderTests.cs`, `SnapshotWalkTests.cs`, `PlaceholderSecretTests.cs`.
  Its documentation: `docs/integrating.md`, "Render the text per recipient".
- What the repo is: an EF Core workflow module for DevExpress XAF, shipped as NuGet packages to XAF hosts. A host's
  dispatcher calls `Render` once per recipient; the text goes out by mail. The in-app list calls it through
  `WorkflowNotification.Text`.
- DevExpress 26.2 sources: `C:\Program Files\DevExpress 26.2\Components\Sources`. The relevant files:
  - `DevExpress.ExpressApp\DevExpress.ExpressApp.Security\SecurityStrategy\SelectDataSecurity.cs`, `SecurityStrategy.cs`,
    `PermissionPolicy\PermissionRequestProcessor.cs`, `PermissionPolicy\SelectCriteriaProcessor.cs`;
  - `DevExpress.ExpressApp.Modules\DevExpress.EntityFrameworkCore.Security\Security\SecuredEFCoreServerExpressionEvaluator.cs`,
    `SecuredEFCoreObjectSpace.cs`, `SecurityPermissionProcessor.cs`, `SecurityPermissionProcessorProvider.cs`;
    `Query\SecurityQueryCompiler.cs`; `Infrastructure\SecurityOptionsExtension.cs`;
  - `DevExpress.ExpressApp\DevExpress.ExpressApp.EFCore` (`EFCoreObjectSpace`).

## Earlier rounds

None. The repo has no assumption register.

## Measured, not assumed

A spike in the test project ran the plan's database check (step 1.5, with member criteria only) for 96 combinations on
DevExpress 26.2.3; it gave the expected answer in all of them, while `CanRead` was wrong in many. NOT yet run: the object
criteria joined to it, composite keys, the calculated-member check (section 2).

## Accepted for now, do not report (unless this plan makes one worse; then say how)

- `CanWrite` has the same fault in `WorkflowRuntime.cs` (the Write check for start and fire): CARD-3681.
- The DevExpress faults themselves: CARD-3675 and CARD-3676.
- Middle Tier is unsupported: CARD-2810.
- `{Buyer.StoredPassword}` and other secrets are refused by another rule: CARD-2909.

## Scope

The plan, and whether it closes the leak without opening another. Not wanted: style, naming, praise, features deferred to
later cards. An empty findings list is the right answer when the plan is sound; do not pad.

## Questions

1. For each finding of earlier rounds: FIXED / NOT FIXED / OBSOLETE. (No earlier rounds: answer "none".)
2. Is there a role setup in which `GetObjectCriteria` plus `GetMemberCriteria` (joined with AND, per key) says yes while the
   user may not read that member of that record? Look at several roles, `RolesMergingMode`, the permission policies
   (AllowAll, ReadOnlyAll, DenyAll), inherited types, associated types, and member permissions on a base class.
3. And the reverse: a setup where that join says no for a user who may read the value (a role with only member grants, for
   example), so that every mail is masked?
4. Step 1.4 falls back to `CanRead` when DevExpress returns no criteria. Is there a case where it returns none although the
   answer depends on the record, so that the leak stays?
5. Does switching `EnableSecurity` off for one count on the user's own context leave anything behind: a cached compiled
   query, a cached permission processor, a tracked entity, a post-processor queue, an effect on a concurrent query? Compare
   with DevExpress's own use.
6. Does `GetObjectsCount` on a secured space do what the plan needs (criteria with `CurrentUserId()`, with a list, with a
   free join `[<Type>]`, with a soft-deleted related record), or would another call be right?
7. Section 2 masks a calculated member when the record holds a non-default value the user is denied. Which inputs still leak
   through a calculated member, a collection count or a record without a default member, other than a getter that walks on
   to another record?
8. Every ASSUMPTION the plan depends on: name the test (existing or listed in the plan) that proves it, or say none exists.

## Finding format

Per finding: severity (BLOCKING: a leak, data loss, more open than the spec, injection, or a wrong claim the plan rests on;
SHOULD-FIX; ACCEPTED-RISK), file and line, the concrete input that goes wrong, a fix, and VERIFIED or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
