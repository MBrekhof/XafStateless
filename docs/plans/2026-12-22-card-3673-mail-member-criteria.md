# CARD-3673: a workflow mail shows a value its reader is denied (DevExpress 26.2)

## Changes after the review (these override the rest)

Round 1 (`docs/reviews/2026-12-22-CARD-3673/`): 3 blocking, 3 should-fix; one of the blocking ones (B1) did not hold when run.

- **1.2, unknown member:** a member the type no longer has masks. DevExpress returns no criteria for it.
- **1.5, criteria the database cannot judge** (over an unmapped member, a function without a translation): mask that read,
  never throw. Database errors go through. The switch is read with `GetService(typeof(...))`, since EF's own
  `GetService<T>` throws when it is missing.
- **B1, roles that add up:** with `AutoAssociationReferencePropertyMode` on, two roles can together show a member neither
  shows alone. DevExpress does the same in the application (the record loads with the value, `CanRead` says yes), so the
  notice follows it. No extra rule; a test compares the two.
- **A reference reassigned to a hidden record** now masks what the notice named before, with and without prefetch.
  DevExpress's criteria for a reference member include those on the record it refers to now. Before, it showed (26.2) or
  depended on prefetch (26.1).
- **2, calculated members:** the question is whether DevExpress blanked a denied member, not whether its value looks blank. A
  scalar is blanked when it is in the record's `ISecuredObject.SecuredKeyValuePairs`; a reference when it is null. Keys and
  lists are left out.
- **Where:** a class of its own, `Services/ReadJudge.cs`, not inside `WorkflowNotifications`.
- **Tests:** the matrix also runs with the reference mode AllMembers (the demo's setting).

## Problem

`WorkflowNotifications.Render` asks `security.CanRead(space, record, member)` before it shows a snapshotted value. On
DevExpress 26.2.3 that answer is wrong when the permission's criteria go through a reference the user may not read:
DevExpress judges the criteria in memory, on a record whose unreadable reference is empty.

Measured 2026-12-22 in this repo's tests (DevExpress 26.2.3, 96 combinations: 4 criteria, member Allow or Deny, read on
users or not, prefetch or not, buyer is me / another / nobody):

- **Leak:** member Deny `[Buyer.ID] = CurrentUserId()`, no read on ApplicationUser: the buyer sees Amount and
  Workflow.StateKey. Also member Allow `Not([Buyer.ID] = CurrentUserId())` and member Allow `[Buyer] Is Null`.
- **Reverse:** the opposite three mask a value the user may read.
- **Criteria over a list** (`[Buyer.Roles][...].Count() = 0`): the same leak and the same reverse. With `Buyer` empty it is
  wrong even when users are readable: SQL counts 0, memory gets no answer.
- **A calculated member leaks too** (not on the card): `{Summary}` = `Title (Amount)` is filled from the loaded record.
  Without prefetch, DevExpress leaves the denied Amount in that record (`Desk (12.00)`); with prefetch it blanks it for the
  owner criteria, but not for the list criteria.
- **The database is right in all 96:** the criteria DevExpress itself builds
  (`ISelectDataSecurity.GetMemberCriteria(type, member)`), run as a count on the record's key with the context's security
  switched off, gave the expected answer every time.

## Fix

All in `src/XafStateless.Module/Services/WorkflowNotifications.cs`; the public API stays as it is.

### 1. `Granted`: the database judges

```csharp
static bool Granted(EFCoreObjectSpace space, IRequestSecurityStrategy security, object record, string? member)
```

1. `type` = the record's runtime type (`FindTypeInfo(record.GetType())`, which unwraps proxies).
2. `security` must be an `ISelectDataSecurityProvider` (DevExpress's `SecurityStrategy` is one); otherwise false (mask).
3. `criteria` = `CreateSelectDataSecurity(space)`: `GetObjectCriteria(type)`, plus `GetMemberCriteria(type, member)` when
   there is a member. These are the strings DevExpress's own query rewriter uses, already merged over the user's roles.
4. No criteria (an administrator, an unsecured type, an unconditional grant, or a host's own request processor that gives
   none): `security.CanRead(space, record, member)`, as today. Nothing depends on the record then.
5. Otherwise: `space.GetObjectsCount(type, key AND criteria) == 1` with `ISecurityEnabledOption.EnableSecurity = false`
   on the context, restored in `finally`. The key uses every key member. This is what DevExpress's
   `SecuredEFCoreServerExpressionEvaluator.EvaluateCore` does to judge criteria on the server; the space still resolves
   `CurrentUserId()` (`SecuredEFCoreObjectSpace.UpdateCriteria`). No such option on the context (not a secured EF Core
   context): false (mask).

A count returns no entity, so nothing unsecured enters the user's space.

`MayRead` keeps its secured `Load` by key and calls `Granted` instead of `CanRead`. So does the live path (a 0.4.x row or a
`Live` placeholder).

### 2. A calculated member on a record with a leaked value

The live path fills a calculated member, a collection count or a record without a default member from the user's space,
trusting that space to have blanked what is denied. Where a read is not a stored member, `Render` also checks the record's
own stored members: one that has member criteria, holds a non-default value in the space, and is not `Granted`, masks the
placeholder. A member the space did blank changes nothing (`S=Desk (0)` stays, as `A_calculated_member_is_filled_at_render_time`
pins).

Limit, to be documented: this covers the record the calculated member sits on. A getter that walks on to another record
reads what DevExpress loaded there, unchecked.

### 3. Not in this card

- `CanWrite` has the same fault in the runtime's Write check (start and fire). Own card, minted with a repro.
- The DevExpress faults themselves, accepted by Martin for the 26.2 upgrade (CARD-3676, CARD-3675, bpg board).

## Tests (`NotificationRenderTests.MemberCriteria.cs`, a partial of `NotificationRenderTests`)

1. The matrix as a theory: criteria (the three owner forms and the list form) x Allow/Deny x users readable x prefetch, each
   for buyer me / another / nobody; `{Amount}` (plain), `{Workflow}` and `{Workflow.StateKey}` (reference, path) expected
   from the criteria itself; `{Summary}` never shows a denied Amount.
2. Member criteria on the referenced record: Deny on `WorkflowInstance.StateKey` through its unreadable `Definition`.
3. Two roles: one denies by criteria, the other grants the member unconditionally: shown.
4. The space is secured again after a render (a hidden record stays hidden), also when the count throws.
5. A 0.4.x row (no snapshot) with the leak criteria: masked.
6. Everything in the existing suite unchanged.

Then: pack `0.7.0-dx262b` locally, tell the BPGDemo and BPG sessions. Nothing goes to the private feed.

Docs: `docs/integrating.md`, the "Render the text per recipient" part.
