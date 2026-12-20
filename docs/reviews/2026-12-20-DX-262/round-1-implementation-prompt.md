# DX-262 (CARD-3652) round 1 (implementation): DevExpress 26.1.6 -> 26.2.3

REVIEW ONLY. Do not change any file, run no state-changing git command, start no process and run no build.
Never open `appsettings.Development.json` or `appsettings.Local.json`.

## What is reviewed

- Repo `C:\Projects\XafStateless`, uncommitted working tree against `master` (8fca3aa).
- Diff: `docs/reviews/2026-12-20-DX-262/round-1-implementation.diff`.
- What the repo is: an EF Core workflow module for XAF, shipped as three NuGet packages (Engine, Module, Blazor) to XAF
  hosts. Its security-relevant code is in `src/XafStateless.Module/Services`: `StateLockGuard.cs`, `DefinitionGuard.cs`
  (SaveChanges guards), `RawSql.cs`, `WorkflowNotifications.cs` (per-recipient masking), `WorkflowPermissions.cs` (role
  rows), `WorkflowRuntime.cs`.
- DevExpress 26.2.3 sources: `C:\Program Files\DevExpress 26.2\Components\Sources` (EF Core Security:
  `DevExpress.ExpressApp.Modules\DevExpress.EntityFrameworkCore.Security`).
- Background on what changed: `C:\Projects\_dx-snapshot\26.1.6-to-26.1.7-REPORT.md` and
  `C:\Projects\_dx-snapshot\26.1.6-to-26.2.2-REPORT.md` (sections 4.5, 4.6 and the modules' section 4).

## The change

1. Demo pins to 26.2.3; `DevExpressPackageRange` (`Directory.Build.props`) to `[26.2.3,26.3)`.
2. Third-party pins to what 26.2.3 and EF Core's SQL Server provider require: EF Core 10.0.16, Roslyn 5.6.0,
   Microsoft.Data.SqlClient 6.1.8. The direct `System.Security.Cryptography.Xml` 9.0.18 reference in the demo is gone
   (DevExpress.ExpressApp requires >= 10.0.16).
3. `XafStateless.Module.csproj` no longer references EF Core InMemory and Design: they were there only to lift a host
   from DevExpress's old 8.0.28 minimum; DevExpress.ExpressApp.EFCore 26.2.3 requires 10.0.16 of both.
4. `NotificationRenderTests.A_readable_reference_reassigned_to_a_hidden_one_still_shows`: with prefetched references the
   result changed from masked to shown. Claim: no leak. The notice named a record the viewer may read; the subject has
   since been pointed at a hidden one. 26.2 detaches and nulls a denied prefetched reference
   (`ChangeTracking/SecurityStateManager.cs`, `HideDeniedObject`), so the member check on the subject no longer fails on
   the hidden target. The named record itself is still checked by a secured query (`WorkflowNotifications.Load`).
5. New test `Saving_a_request_keeps_the_references_its_editor_cannot_read` (type-level and member-level denial, with and
   without prefetch): a user who cannot read `Buyer` or `Workflow` edits `Title`; the save is not refused by the guards and
   the hidden foreign keys stay in the row.
6. Docs: `docs/integrating.md`, `README.md`.

No source file under `src` or `demo` changed. Evidence: build succeeds; Engine 59 and Module 344 tests pass; the designer
journey E2E passes 3/3 on a fresh database; a database created by the 26.1.6 build updates with the 26.2.3 build; light
and dark screenshots compared with 26.1.6.

## Accepted for now, do not report (unless this change makes one worse; then say how)

- Hosts must move to DevExpress 26.2 to take the next package version; a 26.1 host stays on 0.6.0.
- Every user signs in again once after the upgrade (26.2 token version claim).
- Icons look different (26.2 icon library); the Locked Members list cells show as text boxes (same on 26.1).
- Middle Tier is unsupported (CARD-2810).

## Scope

The diff, and anything in `src` whose behaviour the 26.2 EF Core Security changes can alter. Not wanted: style, naming,
praise, features deferred to later cards. An empty findings list is the right answer when the change is sound; do not pad.

## Questions

1. (No earlier rounds.) Does any code in `src` run a query shape on a SECURED object space or context that 26.2 refuses
   with `NotSupportedException` (Include forms, compiled queries, ExecuteUpdate/ExecuteDelete, projections of references),
   or read a foreign key or reference there that 26.2 now returns as null/default, so that a guard, the runtime or the
   masking takes a wrong decision? Give the file and line.
2. Is the claim in point 4 right? Is there any input where `WorkflowNotifications.Render` with prefetch now shows a value
   the viewer may not read?
3. `RawSql.CurrentKey` falls back from the navigation to the foreign key. With 26.2's detached references and cleared
   member values, is there a state in which it returns a wrong key, so that `StateLockGuard` or `DefinitionGuard` lets a
   forbidden change through?
4. Does `WorkflowPermissions` rely on association-member criteria being OR-ed into an object-criteria read filter (the
   behaviour 26.1.7 removed), in a way the tests do not cover?
5. Does dropping the InMemory and Design references change what a host restores, compared with what DevExpress 26.2.3
   itself requires?
6. Every ASSUMPTION the change depends on: name the test that proves it, or say none exists.

## Finding format

Per finding: severity (BLOCKING: a leak, data loss, more open than the spec, injection, or a wrong claim the change rests
on; SHOULD-FIX; ACCEPTED-RISK), file and line, the concrete input that goes wrong, a fix, and VERIFIED or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
