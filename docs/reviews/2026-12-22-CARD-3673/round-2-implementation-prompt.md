# CARD-3673 round 2 (implementation): a workflow mail must not show a value its reader is denied

REVIEW ONLY. Do not change any file, run no state-changing git command, start no process and run no build.
Never open `appsettings.Development.json` or `appsettings.Local.json`.

## What is reviewed

- Repo `C:\Projects\XafStateless`, uncommitted working tree against master 2e621c1.
- Diff: `docs/reviews/2026-12-22-CARD-3673/round-2-implementation.diff`.
- Key files: `src/XafStateless.Module/Services/ReadJudge.cs` (new), `Services/WorkflowNotifications.cs`,
  `tests/XafStateless.Module.Tests/NotificationRenderTests.MemberCriteria.cs` (new), `NotificationRenderTests.cs`,
  `docs/integrating.md`.
- What the repo is: an EF Core workflow module for DevExpress XAF, shipped as NuGet packages to XAF hosts. A host's
  dispatcher calls `WorkflowNotifications.Render` once per recipient; the text goes out by mail. The in-app list calls it
  through `WorkflowNotification.Text`.
- DevExpress 26.2 sources: `C:\Program Files\DevExpress 26.2\Components\Sources` (security:
  `DevExpress.ExpressApp\DevExpress.ExpressApp.Security\SecurityStrategy`; EF Core:
  `DevExpress.ExpressApp.Modules\DevExpress.EntityFrameworkCore.Security`).

## The plan

`docs/plans/2026-12-22-card-3673-mail-member-criteria.md`. Its section "Changes after the review" overrides the rest.

## Earlier rounds

`docs/reviews/2026-12-22-CARD-3673/round-1-plan-out.md` and `round-1-plan-decisions.md`. The repo has no assumption register.

Evidence so far: on the old code 28 of the 64 matrix cases failed; now Engine 59 and Module 433 tests pass (twice).

## Accepted for now, do not report (unless this change makes one worse; then say how)

- `CanWrite` has the same fault in `WorkflowRuntime.cs` (the Write check for start and fire): CARD-3681.
- The DevExpress faults themselves: CARD-3675 and CARD-3676.
- Middle Tier is unsupported: CARD-2810.
- With `AutoAssociationReferencePropertyMode` AllMembers, DevExpress lets users read more; the notice follows the
  application.
- A calculated member whose getter reads on into another record is not covered (documented).
- A reference reassigned to a record the reader may not read masks what the notice named before (documented).

## Scope

The diff. Not wanted: style, naming, praise, features deferred to later cards. An empty findings list is the right answer
when the change is sound; do not pad.

## Questions

1. For each finding of round 1: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line or the test that proves it). Is that
   test real and does it exercise that path? B1 was rejected on a measurement: is that rejection right?
2. Is there an input for which `ReadJudge.MayRead` says yes while the application itself hides the value from that user?
3. Does `ReadJudge.IsBlanked` miss a value the space still holds although the user is denied it (owned or complex types,
   converted values, shadow or renamed properties, a member mapped on a base class, a declared foreign key)?
4. The caches: `judged` is keyed by the record and the criteria and lives for one `Render`; `CreateSelectDataSecurity(space)`
   is DevExpress's own per-space instance. Can either answer for the wrong user, record or moment?
5. Can the exception filter in `Fits` hide a real database failure, or let a criteria problem still break a whole mail?
6. A record that is new or changed but unsaved in the user's space, or whose key is composite: what does `Fits` answer, and
   is that safe?
7. Is there a common role setup in which this now masks what 0.6.0 showed rightly, other than the reassigned reference?
8. Every ASSUMPTION the change depends on: name the test that proves it, or say none exists.

## Finding format

Per finding: severity (BLOCKING: a leak, data loss, more open than the spec, injection, or a wrong claim the change rests
on; SHOULD-FIX; ACCEPTED-RISK), file and line, the concrete input that goes wrong, a fix, and VERIFIED or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
