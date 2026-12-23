Reviewed [2026-12-23-card-3681-write-check.md](file:///C:/Projects/XafStateless/docs/plans/2026-12-23-card-3681-write-check.md) against [WorkflowRuntime.cs](file:///C:/Projects/XafStateless/src/XafStateless.Module/Services/WorkflowRuntime.cs), [SubjectWorkflowController.cs](file:///C:/Projects/XafStateless/src/XafStateless.Module/Controllers/SubjectWorkflowController.cs), [ReadJudge.cs](file:///C:/Projects/XafStateless/src/XafStateless.Module/Services/ReadJudge.cs), and the DevExpress 26.2 sources. Review only; nothing was edited or run. `VERIFIED` below means traced in source, not executed.

## Findings

### B1. BLOCKING: composite `SecuredEFCoreObjectSpace` bypasses Multi-Tenancy read-only shared-type security (and toggles security on the wrong `DbContext`)
- **Where:** [2026-12-23-card-3681-write-check.md](file:///C:/Projects/XafStateless/docs/plans/2026-12-23-card-3681-write-check.md#L20-L36), [ReadJudge.cs](file:///C:/Projects/XafStateless/src/XafStateless.Module/Services/ReadJudge.cs#L20), [WorkflowRuntime.cs](file:///C:/Projects/XafStateless/src/XafStateless.Module/Services/WorkflowRuntime.cs#L233-L236). DevExpress: [SecurityStrategyComplex.cs](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/DevExpress.ExpressApp/DevExpress.ExpressApp.Security/SecurityStrategy/SecurityStrategyComplex.cs#L147-L173), [MultiTenantReadOnlySelectDataSecurity.cs](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/DevExpress.ExpressApp/DevExpress.ExpressApp.MultiTenancy/Services/MultiTenantReadOnlySelectDataSecurity.cs#L64-L120), [EFCoreObjectSpace.cs](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/DevExpress.ExpressApp/DevExpress.ExpressApp.EFCore/EFCoreObjectSpace.cs#L409-L418), [EFCoreObjectSpace.cs](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/DevExpress.ExpressApp/DevExpress.ExpressApp.EFCore/EFCoreObjectSpace.cs#L839-L858), [CompositeObjectSpace.cs](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/DevExpress.ExpressApp/DevExpress.ExpressApp/CompositeObjectSpace.cs#L518-L533).
- **Input:** A multi-tenant host with a shared host-DB `IWorkflowSubject` type. A tenant's `SecuredEFCoreObjectSpace` (which inherits `CompositeObjectSpace`) carries the shared host-DB `SecuredEFCoreObjectSpace` in `AdditionalObjectSpaces` (configured with `IsReadOnlyAccessToSharedDataInHostDatabase = true`). A **Tenant Administrator** (`IsAdministrative = true`) calls `WorkflowRuntime.Start` or `Fire` passing that tenant `SecuredEFCoreObjectSpace` as `c.Secured`.
  - `c.Secured.GetObjectByKey` succeeds via `CompositeObjectSpace` delegation (`EFCoreObjectSpace.cs:855`).
  - Today: `CanWrite` goes through `SecurityStrategyComplex.GetObjectSpace`, which unwraps `c.Secured` to the additional host space -> `MultiTenantReadOnlySelectDataSecurity` -> returns `false`.
  - Plan: `PermissionJudge` calls `security.CreateSelectDataSecurity(space)` on the **tenant** space instead of the additional host space, getting the tenant's `SelectDataSecurity`. Step 2 (`permissions.IsGranted(new AdministrativePermissionRequest())`) returns `true`, allowing the Tenant Administrator to Start/Fire on a read-only shared host record.
  - Same unwrapping bug in a non-multitenant multi-`DbContext` host where the subject lives in an `AdditionalObjectSpace`: `Fits` flips `ISecurityEnabledOption.EnableSecurity = false` on the outer `DbContext`, while `space.GetObjectsCount` delegates to the additional space's `DbContext` with security still on.
- **Fix:** Before constructing `PermissionJudge` (or inside a factory/helper shared by `WorkflowRuntime.Load` and `SubjectWorkflowController.Refill`), resolve the owning object space for `type.Type` just as [WorkflowCommand.SpaceFor](file:///C:/Projects/XafStateless/src/XafStateless.Module/Controllers/WorkflowCommand.cs#L52-L60) does (`space is CompositeObjectSpace c && !c.IsKnownType(type.Type, false)` -> `c.AdditionalObjectSpaces.FirstOrDefault(a => a.IsKnownType(type.Type))`), and require that owning space to be both `EFCoreObjectSpace` and `ISecuredObjectSpace` (refuse otherwise).
- **Status:** VERIFIED.

### S1. SHOULD-FIX: steps 2 and 3 throw `KeyNotFoundException` when a host omits a processor on `SelectDataSecurity`
- **Where:** [2026-12-23-card-3681-write-check.md](file:///C:/Projects/XafStateless/docs/plans/2026-12-23-card-3681-write-check.md#L24-L29). DevExpress: [SelectDataSecurity.cs](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/DevExpress.ExpressApp/DevExpress.ExpressApp.Security/SecurityStrategy/SelectDataSecurity.cs#L199-L225), [SelectDataSecurity.cs](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/DevExpress.ExpressApp/DevExpress.ExpressApp.Security/SecurityStrategy/SelectDataSecurity.cs#L262-L279).
- **Input:** A host using `SecurityStrategy.CustomizeRequestProcessors` (or a custom `SelectDataSecurity`) where `typeof(ServerPermissionRequest)` or `typeof(AdministrativePermissionRequest)` is absent from `processors`.
  - Step 3: `SelectDataSecurity.GetRequestProcessor(typeof(ServerPermissionRequest))` throws `KeyNotFoundException` instead of falling back to `CanWrite`.
  - Step 2: `SelectDataSecurity.IsGranted(new AdministrativePermissionRequest())` checks `IsAdministrator()` (safely returns `false`), then falls through to `IsGrantedCore(permissionRequest)` -> `GetRequestProcessor(typeof(AdministrativePermissionRequest))` -> throws `KeyNotFoundException`.
- **Fix:** When `permissions is SelectDataSecurity sds`, guard both calls with `sds.IsRequestProcessorRegistered(typeof(AdministrativePermissionRequest))` and `sds.IsRequestProcessorRegistered(typeof(ServerPermissionRequest))`. Also pass `type` (`ITypeInfo`) or `space.TypesInfo` to `SecurityStrategy.IsSecuredType` so non-global `ITypesInfo` instances are respected.
- **Status:** VERIFIED.

### S2. SHOULD-FIX: listed tests miss several branches the plan introduces or depends on
- **Where:** [2026-12-23-card-3681-write-check.md](file:///C:/Projects/XafStateless/docs/plans/2026-12-23-card-3681-write-check.md#L34-L43), [2026-12-23-card-3681-write-check.md](file:///C:/Projects/XafStateless/docs/plans/2026-12-23-card-3681-write-check.md#L50-L59).
- **Input:**
  1. `SubjectWorkflowController.Refill`: neither an existing subject with Write criteria over an unreadable reference nor a **new, unsaved subject** (`IsNewObject` fallback to `CanWrite`) is tested. Omitting the `IsNewObject` branch would hide `Start` on every new record under object Write criteria while passing all 6 listed tests.
  2. Multi-role merged criteria: listed test 6 pairs a criteria-deny role with an unconditional type-grant role, which makes `GetObjectCriteria` return `[]` and hit the step 4 `CanWrite` fallback without testing merged SQL criteria. Neither two criteria-bearing roles, nor `RolesMergingMode.GrantedInAllRoles`, nor `AutoAssociationReferencePropertyMode.AllMembers` (enabled by the demo) is listed.
  3. Non-EF-Core `ISecuredObjectSpace` refusal (line 35) and ignoring unsaved in-memory edits in `c.Secured` (line 42) have no tests.
- **Fix:** Add tests covering: (a) the helper behind `Refill` for both a saved subject (criteria over unreadable reference) and an unsaved new subject (`IsNewObject`), (b) two roles both with Write criteria under `GrantedInAnyRole` and `GrantedInAllRoles`, and matrix runs in `AutoAssociationReferencePropertyMode.AllMembers`, (c) a non-EF `ISecuredObjectSpace` stub being refused, and (d) an unsaved modification on `c.Secured` not altering `Start`/`Fire` authorization on the saved row.
- **Status:** VERIFIED.

### A1. ACCEPTED-RISK: one role's non-SQL Write criteria poison another role's valid SQL criteria under `GrantedInAnyRole`
- **Where:** [2026-12-23-card-3681-write-check.md](file:///C:/Projects/XafStateless/docs/plans/2026-12-23-card-3681-write-check.md#L26-L32). DevExpress: [PermissionRequestProcessor.cs](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/DevExpress.ExpressApp/DevExpress.ExpressApp.Security/SecurityStrategy/PermissionPolicy/PermissionRequestProcessor.cs#L534-L552).
- **Input:** `RolesMergingMode.GrantedInAnyRole`, no unreadable reference. Role 1 grants Write with SQL-translatable criteria `[Amount] < 100` (holds on a 50-dollar request). Role 2 grants Write with unmapped criteria `[Summary] = 'x'`.
  - `CanWrite` evaluates role by role and returns `true`.
  - `GetObjectCriteria(type, Write)` returns the single merged string `([Amount] < 100) Or ([Summary] = 'x')`; EF Core fails to translate `Summary` and `Fits` catches the error and returns `false` (fails closed).
- **Fix:** None practical through DevExpress's public API (`permissionsGroupedByRole` is private; per-role `GetObjectCriteria` is not exposed). Fails closed, consistent with step 5. Worth one sentence in docs if hosts use calculated properties in Write criteria.
- **Status:** VERIFIED.

---

## Answers

### 1. Earlier rounds
None.

### 2. Does `PermissionRequestProcessor.GetObjectCriteria(type, Write)` match `CanWrite(space, record)` when no reference is unreadable?
They call the same `GetObjectCriteriaCore(typeInfo, ..., SecurityOperations.Write, role)` per role and merge with `CriteriaHelper.Or` (`GrantedInAnyRole`) / `CriteriaHelper.And` (`GrantedInAllRoles`), so they **agree** across:
- **Several roles & `RolesMergingMode`** (including 0 roles -> `1 = 0` -> `false`; unconditional `null` + criteria `C` under `GrantedInAllRoles` -> `CriteriaHelper.And(null, C) = C` and `CriteriaHelper.And(C, null) = C`; unconditional under `GrantedInAnyRole` -> `[]` -> `CanWrite` -> `true`).
- **Member-only Write grants** (`SelectCriteriaProcessor.GetObjectCriteriaCore` runs the same per-member loop for `Write` in both paths, OR-ing member Write grants/criteria into object Write criteria).
- **Deny rows & policies** (`AllowAllByDefault`, `ReadOnlyAllByDefault`, `DenyAllByDefault`: `ObjectPermissionsContainer.IsOperationAllowByPolicy` treats `ReadOnlyAll` as `false` for `Write`, `AllowAll` as `true`, `DenyAll` as `false`; identical in both paths).
- **Inherited types** (both unwrap proxies via `TypesInfo.FindTypeInfo(record.GetType()).Type`, and `ObjectPermissionsContainer` walks `TryGetBaseProcessType`).
- **Associations** (`Auto` / `ExtendedAuto` / `Manual` use the same `SelectCriteriaProcessor` instance).

They **differ** in three setups (all without unreadable references):
1. **`AutoAssociationReferencePropertyMode` != `None` (`AllMembers` / `DefaultMember`) with a non-association reference to the subject type:**
   - Setup: `AutoAssociationReferencePropertyMode = AllMembers` (as in the demo); `DenyAllByDefault` or `ReadOnlyAllByDefault`; `Order` has a persistent non-association reference `Request` to `PurchaseRequest`; role has `Read` on `PurchaseRequest`, no type-level `Write` on `PurchaseRequest` (none, or object Write criteria failing on this row), and `Write` on `Order`. Take a `PurchaseRequest` not referenced by any `Order`.
   - On a fresh `SelectDataSecurity`: `CanWrite` calls `IsObjectGranted`, which sets `joinOperatorResultsCache.SetFreeJoinCriteriaProcessMode(true)` ([PermissionRequestProcessor.cs](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/DevExpress.ExpressApp/DevExpress.ExpressApp.Security/SecurityStrategy/PermissionPolicy/PermissionRequestProcessor.cs#L426)), replacing the free join `[<Order>][^.ID = Request.ID].Exists()` with `"True"` ([JoinOperatorResultsCache.cs](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/DevExpress.ExpressApp/DevExpress.ExpressApp.Security/Utils/JoinOperatorResultsCache.cs#L63)) -> `CanWrite` returns **`true`**. `GetObjectCriteria(type, Write)` leaves `skipOwnerObjectsCheck = false` -> returns the real free join -> SQL count is 0 -> `MayWrite` returns **`false`** (stricter, and faithful to the join).
   - Caveat (DevExpress's own cache bug): `criteriaCacheDictionary` ([PermissionRequestProcessor.cs](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/DevExpress.ExpressApp/DevExpress.ExpressApp.Security/SecurityStrategy/PermissionPolicy/PermissionRequestProcessor.cs#L60)) does not key on `skipOwnerObjectsCheck`, so if XAF UI calls `CanWrite` first on `View.ObjectSpace`, `"True"` is cached and `GetObjectCriteria` then sees `"True"` too (no more open than `CanWrite`, but order-dependent).
2. **Inherited association owner with a view-owned `ObjectSpace` (`associatedType != null`):**
   - Setup: `BaseParent`, `DerivedParent : BaseParent`; `Child` (`IWorkflowSubject`) has `[Association] BaseParent Parent`; `AssociationPermissionsMode.Auto`; role grants `Write` on `DerivedParent` only (none on `BaseParent` or `Child`). `space.Owner` is a `DetailView` of `DerivedParent`.
   - `CanWrite` passes `associatedType = DerivedParent` via [PermissionRequestProcessorWrapper.GetAssociatedType](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/DevExpress.ExpressApp/DevExpress.ExpressApp.Security/SecurityStrategy/PermissionPolicy/PermissionRequestProcessorWrapper.cs#L77-L88) -> [SelectCriteriaProcessor.GetAssociationPermissionsContainer](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/DevExpress.ExpressApp/DevExpress.ExpressApp.Security/SecurityStrategy/PermissionPolicy/SelectCriteriaProcessor.cs#L617) upgrades `BaseParent` to `DerivedParent` -> **`true`**. `GetObjectCriteria(typeof(Child), Write)` passes `associatedTypeInfo = null` -> checks `BaseParent` -> `"1 = 0"` -> **`false`**.
3. **Non-SQL criteria (unmapped/calculated member or untranslatable custom function), single role or two-role poisoning (A1):**
   - `CanWrite` evaluates in memory -> **`true`**; `MayWrite` fails SQL translation -> **`false`**.

*(Note: on a host configured with EF Core `UseRelationalNulls()`, SQL three-valued logic on `Not([Nullable] = ...)` could also differ from C# in-memory evaluation; default EF Core uses C# null semantics.)*

### 3. Is reaching the processor in step 3 sound for every 26.2 `SecurityStrategy`, and does the `CanWrite` fallback reopen the hole anywhere common?
- **Standard `SecurityStrategyComplex`:** Sound. `SelectDataSecurityProvider.CreateProcessors` always registers `PermissionRequestProcessor` (for `IPermissionPolicyUser`; non-`IPermissionPolicyUser` is unsupported in 26.2).
- **Verbose logging (`TraceLevel.Verbose`):** Sound. `SelectDataSecurityProvider.GetPermissionRequestProcessor` creates [PermissionRequestProcessorLogger](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/DevExpress.ExpressApp/DevExpress.ExpressApp.Security/SecurityStrategy/PermissionPolicy/PermissionRequestProcessorLogger.cs#L47), which **subclasses `PermissionRequestProcessor`**, so `as PermissionRequestProcessor` succeeds and `GetObjectCriteria(type, Write)` works.
- **Multi-tenancy:**
  - Normal tenant/host operations use standard `SelectDataSecurity` -> sound.
  - Host accessing tenant DB (`IsFullAccessToDataInTenantDatabase`) gets `EmptySelectDataSecurity` -> step 2 returns `true` -> sound.
  - Tenant accessing shared host DB (`IsReadOnlyAccessToSharedDataInHostDatabase`) gets `MultiTenantReadOnlySelectDataSecurity` -> step 2 returns `false`, step 3 falls back to `CanWrite` -> `false` -> sound **only if `space` is already the host's additional object space**; broken when `c.Secured` is the tenant's composite `SecuredEFCoreObjectSpace` (**B1**).
- **Custom processors / `CustomizeRequestProcessors`:**
  - Missing `ServerPermissionRequest` or `AdministrativePermissionRequest` throws `KeyNotFoundException` instead of falling back (**S1**).
  - If a host wraps `PermissionRequestProcessor` in a custom decorator via `CustomizeRequestProcessors`, `as PermissionRequestProcessor` is `null` and the `CanWrite` fallback reopens the DevExpress fault for that custom host (not common).
- **Anonymous (`User == null`):** `AllowAnonymousAccess = true` -> `EmptySelectDataSecurity` -> step 2 returns `true`. `AllowAnonymousAccess = false` -> `AnonymousSelectDataSecurity` -> step 2 returns `false` (`IsSecuredType(null)` is `true`, `descriptor` is `null`), step 3 falls back to `CanWrite` (only affects anonymous writes with `AnonymousAllowedTypes` criteria over an unreadable reference — not common).

### 4. Other checks in `src` deciding with in-memory criteria on a secured record
None (outside CARD-3673's `ReadJudge` / `WorkflowNotifications`, which is accepted for now). Every other criteria/expression evaluation in `src` runs on the **non-secured** command space `x.Os` ([WorkflowRuntime.cs:254](file:///C:/Projects/XafStateless/src/XafStateless.Module/Services/WorkflowRuntime.cs#L254), [WorkflowRuntime.cs:385](file:///C:/Projects/XafStateless/src/XafStateless.Module/Services/WorkflowRuntime.cs#L385), and `RuleSetEvaluator.Apply` called from `WorkflowRuntime.Enter`). `MyTasksController.Criteria` runs as a DB query; `StateLockAppearanceController` emits only `null` or `"1 = 0"`.

### 5. Does judging the saved record instead of the one in the view let anything through, or refuse anything, that matters?
- **UI path (`SubjectWorkflowController` -> `WorkflowCommand.Run`):** [WorkflowCommand.Run](file:///C:/Projects/XafStateless/src/XafStateless.Module/Controllers/WorkflowCommand.cs#L85-L97) commits `view.ObjectSpace` before calling `Start` or `Fire`, so the saved record equals the view's record there. `Refill` only subscribes to `CurrentObjectChanged`, `Committed`, and `Reloaded` (not `ObjectChanged`), so it already only runs on saved/clean records except for a **new, unsaved subject**, which the plan explicitly routes to `CanWrite` (where DevExpress sets `targetObject = null` for `IsNewObject`, keeping `Start` visible until `Save` + runtime re-check).
- **Direct callers (`WorkflowRuntime.Start` / `Fire` / `Available`):** Judging the saved record is **safer** than before. The runtime always loads and mutates the persisted row in a fresh command space (`NewCommandSpace`); previously, an unsaved in-memory edit on `c.Secured` could satisfy `CanWrite` while the persisted row did not. Judging the saved row closes that mismatch and does not refuse anything valid, since unsaved edits in `c.Secured` are never seen by the runtime anyway.
- **Minor implementation note for `Refill`:** Make sure `Refill` gates `PermissionJudge` on `View.ObjectSpace is ISecuredObjectSpace` (matching `WorkflowRuntime.Load`), because calling `Fits` on a non-secured `EFCoreObjectSpace` returns `false` (no `ISecurityEnabledOption` on its `DbContext`).

### 6. Assumptions and test coverage

| Assumption | Proving test (existing or listed) |
|---|---|
| Write criteria (`Not(mine)`, `mine`, `[Buyer] Is Null`), Allow & Deny, users readable or not, prefetch or not, for Start & Fire | Listed test 1 |
| `Available` matches `Fire` refusal | Listed test 2 |
| Admin, type Write Allow, and Read-only roles behave as expected | Listed test 3; existing `PermissionTests.Read_only_caller_cannot_start_or_fire` |
| Member-only unconditional Write grant gives the same answer as before | Listed test 4 (member-only Write *with criteria* has no test) |
| Non-SQL criteria refuse with the standard message and no exception | Listed test 5 |
| Two roles: criteria-deny + type-grant -> allowed | Listed test 6 (hits step 4 fallback; **none** for two roles both with criteria) |
| `RolesMergingMode.GrantedInAllRoles` | **None** |
| `AllowAllByDefault` and `ReadOnlyAllByDefault` policies | **None** |
| `AutoAssociationReferencePropertyMode.AllMembers` (demo mode) | **None** (only tested for `MayRead` in CARD-3673) |
| Verbose logger (`PermissionRequestProcessorLogger`) reaches `PermissionRequestProcessor` | **None** (verified in source) |
| `SubjectWorkflowController.Refill` matches runtime on saved records and uses `CanWrite` on `IsNewObject` | **None** (S2) |
| Non-EF-Core `ISecuredObjectSpace` is refused | **None** (S2) |
| Secured space with `c.Security == null` is refused | Existing `PermissionTests.Secured_caller_without_security_strategy_is_refused` |
| Unsecured space / system caller skips Write check | Existing `WorkflowRuntimeTests` |
| Unsaved edits in `c.Secured` do not affect `MayWrite` | **None** (S2) |
| Composite `SecuredEFCoreObjectSpace` (Multi-Tenancy shared type / multi-`DbContext`) | **None** — currently **false** (B1) |
| Custom `SelectDataSecurity` / `CustomizeRequestProcessors` fallback without throwing | **None** — currently **false** if processor unregistered (S1) |
| Inherited subject types and association-derived Write permissions | **None** |
| Context remains secured after `MayWrite` (normal and after SQL translation error) | Existing `NotificationRenderTests.The_space_is_secured_again_after_a_render` covers `Fits` via `MayRead`; none directly for `MayWrite` |

BLOCKING: 1, SHOULD-FIX: 2, ACCEPTED-RISK: 1
