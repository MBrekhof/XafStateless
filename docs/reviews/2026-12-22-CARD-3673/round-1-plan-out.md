# CARD-3673 round 1 (plan): external review

Reviewed: `C:\Projects\XafStateless\docs\plans\2026-12-22-card-3673-mail-member-criteria.md` against master 2e621c1 and the DevExpress 26.2 sources. Nothing was run. "VERIFIED" below means traced in the source, not executed.

**Verdict:** the mechanism is right: DevExpress's own criteria, counted by key with `EnableSecurity` off. As written it opens two leaks that `CanRead` does not have today (B1, B2). Section 2 also still discloses a denied value when that value is the default (B3). All three have small fixes.

DevExpress paths are relative to `C:\Program Files\DevExpress 26.2\Components\Sources`.
- `SEC` = `DevExpress.ExpressApp\DevExpress.ExpressApp.Security\SecurityStrategy`
- `EFS` = `DevExpress.ExpressApp.Modules\DevExpress.EntityFrameworkCore.Security`

## Findings

### B1. BLOCKING: the criteria merged over roles say yes where no single role does (reference mode not `None`)
**Where:** plan lines 36-37 ("already merged over the user's roles") and step 5. `SEC\PermissionPolicy\PermissionRequestProcessor.cs`, `GetMemberCriteriaCore` and `GetMemberCriteria`; `Utils\JoinOperatorResultsCache.cs`; `AutoAssociationSelectCriteriaProcessor.GetReferenceWithoutAssociationCriteria`.

**Cause:**
- With `SecurityStrategy.AutoAssociationReferencePropertyMode` other than `None`, a type may be readable only because a readable record refers to it. The object criteria then hold a free join, J.
- `GetMemberCriteriaCore` calls `SetFreeJoinCriteriaProcessMode(true)`, which replaces that join by the constant `True`. The member criteria are therefore valid only together with the object criteria **of the same role**.
- The plan joins (O1 or O2) and (M1 or M2), which loses that pairing.
- The demo sets this mode to `AllMembers` (`demo/XafStateless.Demo.Blazor.Server/Program.cs:34`).

**Input** (mode `AllMembers`, roles merged with `GrantedInAnyRole`, both roles deny by default):
- Role 1: Read on `PurchaseRequest` only. For `ApplicationUser.UserName`: O1 = J ("a request I may read refers to this user"), M1 = `True`.
- Role 2: object Allow on `ApplicationUser` with `[UserName] = 'someone-else'`, plus member Deny on `UserName`. O2 = that criterion, M2 = `1 = 0`.
- A notice with `{Buyer.UserName}` was written while the buyer was someone-else. The request was reassigned since, and no readable request refers to someone-else any more.

**Result:**
- Plan: (J or O2) and (True or False) is true, so the name is shown.
- Per role: role 1 fails on J and role 2 denies the member, so the user may not read it.
- Today `CanRead` masks it. `EvaluateResult` judges object and member criteria per role, and a free join is sent to the server (`TryFitOnServerIfRequired`, `HasFreeJoin`).

**Fix:** when the object criteria contain a `JoinOperand`, or simply when the mode is not `None`, require `security.CanRead(...)` **as well as** the count. This can only mask more. The exact alternative is one count per role, but the public API offers no per-role criteria. Add this two-role case as a test with the mode switched on.

**VERIFIED** (source).

### B2. BLOCKING: a member that no longer exists is shown instead of masked
**Where:** plan steps 3-5. `SEC\PermissionPolicy\AutoAssociationSelectCriteriaProcessor.cs` and `SelectCriteriaProcessor.cs`, `GetMemberCriteriaCore`: `if(memberInfo == null) return null;`. Null means "unconditional", so `GetMemberCriteria` returns an empty list.

**Input:**
- A notice snapshotted `{Amount}`, with `Read.Member = "Amount"`.
- The host's next version renames `Amount` to `Price` and denies `Price`.
- The recipient's role has object criteria on the type, for example `[Title] = 'Desk'`.

**Result:**
- `Render` does not stop it: `type.FindMember(name) is { } path && ...` (`WorkflowNotifications.cs:66`) is skipped for an unknown member, and the snapshot entry is used.
- `Granted` gets object criteria and no member criteria, counts 1, and shows the old amount.
- Today `CanRead` returns false, because `TryExtractMemberPath` fails, and the value masks.
- Without object criteria the plan falls back to `CanRead` and masks. So the answer depends on an unrelated permission.

**Fix:** in `Granted`, return false when `member != null && typeInfo.FindMember(member) == null`, before asking for criteria. Add a test with a snapshot naming an unknown member, for a role with object criteria.

**VERIFIED** (source).

### B3. BLOCKING: section 2 discloses a denied value when it is 0, false, null or empty
**Where:** plan lines 54-57 ("holds a non-default value in the space").

**Input:**
- Member Deny on `PurchaseRequest.Ordered` with `[Buyer.ID] = CurrentUserId()`, users unreadable, no prefetch. This is the plan's own leak case, where DevExpress does not blank the value.
- A calculated member `Status => Ordered ? "ordered" : "open"`.

**Result:**
- `Ordered = true` gives `*******`.
- `Ordered = false` gives `open`, the true denied value.
- The mask itself also tells the reader that the value is true.
- The same holds for `Amount = 0` and `Revisions = null`.

**Fix:** ask whether DevExpress blanked the member, not whether the value looks blank. For each blanked scalar, `EFS\ChangeTracking\SecurityStateManager.cs` (`SetSecuredObjectDefaultValue`) writes `ISecuredObject.SecuredKeyValuePairs[property.Name]`, and that interface is public.
- Scalar rule: not `Granted`, and not in `SecuredKeyValuePairs` (or the record is no `ISecuredObject`), means mask, whatever the value is.
- `S=Desk (0)` for the NoAmount role stays, because that `Amount` is in the pairs.
- Keep the "non-null" rule for reference members. They are filtered in SQL and never enter the pairs. Using the new rule on them would mask `Summary` for every user who cannot read users.

**VERIFIED** (source). That the tracked records here implement `ISecuredObject` is an **ASSUMPTION**; if one does not, the rule masks.

### S1. SHOULD-FIX: section 2 masks every calculated member for a role with only member grants
**Where:** plan lines 54-56. `SecurityStateManager.cs`, `GetDenySecurityProperties`: `if(property.IsKey() || property.IsShadowProperty() || property.IsForeignKey()) continue;`.

**Input:** a deny-by-default role with member Allow on `Contact.First` and `Contact.Last` only, and a placeholder that shows `FullName`.
- `ID` is a stored member. Its member criteria are `1 = 0`, it is never blanked, and it is never default.
- So it is always "a non-default value the user is denied", and `FullName` always masks. Today it shows.
- A list member has the same problem if "stored" includes lists. The collection object is non-null even when its element type is unreadable. `Walk` already needs `IsPersistent && !IsList` for this reason.

**Fix:** check only members that are persistent, not a list and not a key. A declared foreign-key property is also never blanked. Keep it in the check, since masking is the safe side there. Add a test for the member-grants-only role.

**VERIFIED** (source).

### S2. SHOULD-FIX: criteria that SQL cannot express make `Render` throw
**Where:** plan step 5 and test 4 ("also when the count throws").

**Input:** member Deny on `Amount` with criteria over an unmapped member, for example `[Summary] = 'x'`, or a custom function without an EF translation.
- When DevExpress loads whole records it judges member criteria in memory (`SEC\ServerPermissionRequestProcessor.cs`, `TryFitCompiled` and `Fit`), so such a permission works in the host today.
- The count sends it to EF, which throws. One such permission then fails the recipient's whole mail. In the in-app list the exception leaves the `WorkflowNotification.Text` getter.

**Related:** EF Core's `DbContext.GetService<T>()` throws when a service is missing; it does not return null. "No such option: false (mask)" therefore needs `((IInfrastructure<IServiceProvider>)ctx).Instance.GetService(typeof(ISecurityEnabledOption))`.

**Fix:** catch the translation failure (`InvalidOperationException`, `NotSupportedException`) around the count and return false for that read. Do not fall back to `CanRead`, and let database errors through. State this in `docs/integrating.md` and test it.

**VERIFIED** for DevExpress's in-memory path. **ASSUMPTION** for the exact exception types.

### S3. SHOULD-FIX: the evidence and the listed tests cover only reference mode `None`
**Where:** plan lines 9-22 and 67-76.
- `AutoAssociationReferencePropertyMode` is a process-wide static with default `None` (`SEC\SecurityStrategy.cs:178`). No test sets it; the demo sets `AllMembers`.
- All 96 measured combinations therefore ran without free joins in the object criteria and without the `True` replacement from B1. The prompt itself says the object criteria were not yet joined in the spike.

**Fix:** run the matrix in `AllMembers` too, in a non-parallel collection that restores the static. Add the untested cases listed under question 8.

**VERIFIED.**

## Answers

**1. Earlier findings.** None.

**2. A yes for a user who may not read.** Yes, in two setups: B1 and B2. The rest is sound:
- **Several roles, mode `None`:** each role's member criteria already contain its object criteria, so (O1 or O2) and (M1 or M2) equals the per-role answer.
- **`GrantedInAllRoles`:** everything is joined with AND, and `CriteriaHelper.And` handles null and `default` correctly.
- **Policies:** AllowAll and ReadOnlyAll enter through `IsTypeGrantedByPolicy`. DenyAll ends in `1 = 0`. A user without roles also gets `1 = 0`.
- **Inheritance:** `PermissionsContainer` walks the base types for type, object and member permissions, so using the runtime type is right.
- **Associated types:** association criteria are part of the returned strings. I found no further case there.

**3. A no for a user who may read.**
- Not from the join itself. The object criteria include every member grant (`SelectCriteriaProcessor.GetObjectCriteriaCore` joins them with OR), so a role with only member grants passes for the granted members.
- Section 2 does have such a case: S1.
- S2 is an exception, not a no.

**4. No criteria although the answer depends on the record.**
- **DevExpress's own processor:** no. An empty list means administrator, unsecured type, unconditional grant or unknown member. The unknown member is safe in the fallback and unsafe with object criteria (B2).
- **A host's own processor:** one that decides per record but does not implement `ISecurityCriteriaProvider2` returns none, and `CanRead` then gives its answer. That is no worse than today, but it is a remaining limit. One sentence in the docs is enough.

**5. What the switch leaves behind.** Nothing I would report.
- **Compiled queries:** security rewrites the expression in `ExtractParameters`, before the cache key is made. Secured and unsecured forms do not share an entry unless they are the same query.
- **Permission processor:** `SecurityPermissionProcessorProvider` rebuilds it when the option changes. The cost is one rebuild; the select-data security behind it is cached per space.
- **Tracked entities:** a count materializes none.
- **Post-processor queue:** `Execute` calls `DoPostProcess` after the count. Entities still queued then would be processed without security and not blanked. In `Render` the queue is empty, because each earlier query drains it before returning a record. DevExpress's `EvaluateCore` takes the same risk; only `EvaluateForKeysCore` suspends the queue, through an internal member the plan cannot use.
- **Concurrent query:** the option is scoped to the context, so only parallel use of the same `DbContext` is affected, which EF forbids anyway.
- Restore the **old** value, not `true`.

**6. `GetObjectsCount`.** It is the right call.
- **`CurrentUserId()`:** it calls `UpdateCriteria`, which `SecuredEFCoreObjectSpace` overrides with the security patcher.
- **Lists and free joins:** it passes `GetQueryable` to the converter, as `Evaluate` does. With security off, the joined type is read unsecured, which is what judging criteria needs.
- **Prefetch:** it only adds includes, which a count does not use.
- **Soft-deleted related record:** switching security off does not switch off EF's query filters, so the record counts as absent, as in the host's own secured queries. This is an ASSUMPTION; no test covers it.
- Build the condition from operators (`CriteriaOperator.And(key, CriteriaOperator.Parse(...))`), not by joining strings.

**7. What still leaks through a calculated member.**
- Default values: B3.
- A getter that reads a declared foreign key (`BuyerID`) when only `Buyer` is denied. DevExpress never blanks foreign keys, and `BuyerID` has its own permission, so `{BuyerID}` shows too. This is host configuration; worth one sentence in the docs.
- **Collection count:** the rows come through secured queries, and the list member on the way is judged by `Granted`. No further leak found.
- **No default member:** the text is `ToString()`, which reads the record's own members, so the section 2 check fits. Make sure the check runs for a read with a null member as well.

**8. Assumptions and their tests.**

| Assumption | Test |
|---|---|
| Count with member criteria is right (mode `None`) | Listed test 1; measured in the spike |
| Object criteria joined to it | None explicit. Existing `A_reference_the_criteria_do_not_allow_is_masked` and `A_subject_the_recipient_cannot_read_masks_every_placeholder` stop at the secured `Load` |
| Merged criteria equal the per-role answer | Listed test 3 covers only an unconditional grant; false in B1 |
| Same result in mode `AllMembers` / `DefaultMember` | None (S3) |
| `GrantedInAllRoles` | None |
| AllowAll and ReadOnlyAll policies | None listed |
| No criteria means the record does not matter | None; false for an unknown member (B2) |
| Permissions declared on a base class | None |
| Composite key in the count | None. The snapshot path refuses such keys, so only the live path reaches it |
| Security is on again afterwards, also after an exception | Listed test 4 |
| `CurrentUserId()` and list criteria in the count | Listed test 1 |
| Free join in the criteria | None |
| Soft-deleted related record | None |
| A blanked member keeps its text (`S=Chair (0)`) | Existing `A_calculated_member_is_filled_at_render_time` |
| "Non-default" separates leaked from blanked | None; false (B3) |
| Section 2 for a collection count | Existing `A_collection_count_is_filled_at_render_time`, only without security |
| Section 2 for a record without a default member | None under security. `SnapshotWalkTests` checks only that it is live |
| 0.4.x row | Listed test 5 |

BLOCKING: 3, SHOULD-FIX: 3, ACCEPTED-RISK: 0
