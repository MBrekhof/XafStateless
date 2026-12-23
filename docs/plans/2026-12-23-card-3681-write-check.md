# CARD-3681: the runtime's Write check judges criteria wrongly (DevExpress 26.2)

## Problem

Start and Fire require Write on the subject: `WorkflowRuntime.Load` asks `c.Security.CanWrite(c.Secured, secured)`. On
DevExpress 26.2.3 that answer is wrong when the Write criteria go through a reference the user may not read, because
DevExpress judges them in memory, where that reference is empty (CARD-3673 has the same fault for reading).

Measured 2026-12-22 (role: Read on PurchaseRequest by type, Write by object criteria, no read on ApplicationUser):

- Write Allow `Not([Buyer.ID] = CurrentUserId())` ("not your own request"): the buyer fires a transition on their own
  request. With read on users it is refused. Same with and without prefetch.
- Write Allow `[Buyer.ID] = CurrentUserId()`: the buyer is refused although they may write (fails closed).

## Fix

`Services/ReadJudge.cs` (CARD-3673) already runs DevExpress's own criteria as a count on the record's key, with the
context's security off for that query. It becomes `PermissionJudge` and gets a second question:

```csharp
public bool MayWrite(object record)
```

1. No permissions object (`security` is no `ISelectDataSecurityProvider`): false.
2. An administrator (`permissions.IsGranted(new AdministrativePermissionRequest())`) or a type that is not secured
   (`SecurityStrategy.IsSecuredType`): true.
3. The object criteria for Write. `ISecurityCriteriaProvider2` offers them for Read and Delete only, but the public
   `PermissionRequestProcessor.GetObjectCriteria(type, operation)` takes the operation. It is reached with
   `(permissions as SelectDataSecurity)?.GetRequestProcessor(typeof(ServerPermissionRequest)) as PermissionRequestProcessor`.
   Not that type (a host's own processor): `security.CanWrite(space, record)`, as today.
4. No criteria: `security.CanWrite(space, record)`; nothing depends on the record.
5. Otherwise the count, as for reading. Criteria without a SQL form: false (refused).

`WorkflowRuntime.Load` (line 235) uses it when `c.Secured` is an `EFCoreObjectSpace` that is an `ISecuredObjectSpace`. A
secured space that is not an EF Core space: refused, since it cannot be judged; the module supports EF Core only.
`CanWrite` stays the answer for no other case.

`SubjectWorkflowController.Refill` (line 123) shows or hides Start with the same check, so the button and the runtime agree.
A new, unsaved subject is not in the database yet: there `CanWrite` decides, as today; the runtime judges again after the
save the click makes.

Behaviour that changes besides the fault: the check now judges the saved record, not unsaved edits in the user's view. The
command path saves the view first (`WorkflowCommand.Run`), so the two are the same there.

## Not in this card

- Saving the record itself (the XAF Save button) is DevExpress's own check and has DevExpress's own fault.
- Task decisions check the role or the assignee, not Write.

## Tests (`PermissionTests` or a file of its own)

1. Matrix: Write criteria (`Not(mine)`, `mine`, `[Buyer] Is Null`), as Allow and as Deny over a type grant, users readable
   or not, prefetch or not, for a request of the user / of another / of nobody: Fire and Start succeed exactly when the
   criteria say so.
2. `Available` (the list of triggers) is empty exactly when Fire is refused.
3. An administrator and a role with Write by type: allowed. A role with Read only: refused.
4. Write granted on one member only: same answer as before.
5. Criteria without a SQL form: refused with the usual message, no exception.
6. Two roles, one denying by criteria and one granting by type: allowed.

## Changes after the review

These override the text above (round 1, `docs/reviews/2026-12-23-CARD-3681`).

1. The judge asks and counts in the object space that holds the subject type itself (an additional object space for a
   second DbContext or shared tenant data), never in the outer one. Not a secured EF Core space: refused.
2. The administrator check and the request processor are only asked for when registered (`IsRequestProcessorRegistered`);
   otherwise `CanWrite` in that same space.
3. More tests: a new unsaved subject keeps Start visible; two roles that both have Write criteria; reference mode
   AllMembers; an unsaved edit in the caller's space does not change the answer; a subject in an additional space.
4. The class keeps the name `ReadJudge` until it answers both questions; it is renamed `PermissionJudge` in this card.
