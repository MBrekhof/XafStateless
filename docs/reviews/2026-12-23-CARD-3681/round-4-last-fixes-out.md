## Findings

### 1. `BLOCKING` — [PermissionJudge.cs](file:///C:/Projects/XafStateless/src/XafStateless.Module/Services/PermissionJudge.cs#L134) (Fix 6)
- **Concrete input:** A permission whose criteria string contains multiple `;`-separated expressions, e.g. `"[Title] = 'Desk'; [Amount] = 999"` or `"True; [Buyer.ID] = CurrentUserId()"`. `SelectCriteriaProcessor` / `CriteriaHelper` passes a single permission's string through unparsed, and DevExpress's `CriteriaOperator.Parse(string)` (`CriteriaParser.Parse(string, out _)` in [grammar.cs](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/Win/DevExpress.Data/Filtering/grammar.cs#L1060-L1071)) throws `ArgumentException("single criterion expected")` when `lst.Length > 1`. Calling `CriteriaParser.Parse(new Lexer(space, c), out _)[0]` (`grammar.cs:1019`) silently discards every expression after the first `;` and evaluates only `[0]`, allowing reads or writes that DevExpress rejects.
- **Fix:** Replace `[0]` with `.Single()` (or check `parsed.Length == 1` and throw otherwise) so `Length != 1` is caught by `Fits` and returns `false`.
- **Status:** `VERIFIED`

### 2. `SHOULD-FIX` — [WorkflowNotifications.cs](file:///C:/Projects/XafStateless/src/XafStateless.Module/Services/WorkflowNotifications.cs#L186) & [PermissionJudge.cs](file:///C:/Projects/XafStateless/src/XafStateless.Module/Services/PermissionJudge.cs#L113) (Fix 8)
- **Concrete input:**
  1. A live outer `SecuredEFCoreObjectSpace` whose `AdditionalObjectSpaces` contains a **disposed** additional `SecuredEFCoreObjectSpace` holding `OtherSubject`, rendering a notification referencing `OtherSubject`. `WorkflowNotifications.Holds` calls `ef.IsKnownType(type, true)` -> `BaseObjectSpace.IsKnownType` ([BaseObjectSpace.cs](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/DevExpress.ExpressApp/DevExpress.ExpressApp/BaseObjectSpace.cs#L838-L846)), which only checks `entityStore` and ignores `IsDisposed`. `Holds` returns `true`, then `Load` calls `space.GetObjects(...)` on the disposed additional space and throws `ObjectDisposedException` before `PermissionJudge.Owner` is reached (contrary to the round-3 decision that a disposed additional space no longer throws).
  2. Calling `PermissionJudge.Owner` on a disposed `space` for a type not in `space`'s own `entityStore`: `CompositeObjectSpace.DisposeCore` ([CompositeObjectSpace.cs](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/DevExpress.ExpressApp/DevExpress.ExpressApp/CompositeObjectSpace.cs#L121-L131)) sets `additionalObjectSpaces = null`, so line 113 (`space.AdditionalObjectSpaces.FirstOrDefault(...)`) throws `NullReferenceException` instead of returning `null`.
- **Fix:**
  - In `WorkflowNotifications.Holds`: check `!ef.IsDisposed && (ef.IsKnownType(type, false) || (ef.AdditionalObjectSpaces?.Any(s => !s.IsDisposed && s.IsKnownType(type)) ?? false))`.
  - In `PermissionJudge.Owner`: bail out with `if (space.IsDisposed) return owners[type] = null;` (or null-guard `space.AdditionalObjectSpaces?.FirstOrDefault(...)`).
- **Status:** `VERIFIED`

### 3. `SHOULD-FIX` — [PermissionJudge.cs](file:///C:/Projects/XafStateless/src/XafStateless.Module/Services/PermissionJudge.cs#L35) & [PermissionJudge.cs](file:///C:/Projects/XafStateless/src/XafStateless.Module/Services/PermissionJudge.cs#L100) (Fix 7)
- **Concrete input:** Any entity with a non-public EF-mapped property (e.g. `internal string Code { get; set; }`, `protected int Seq { get; set; }`, or a mapped backing field, not shadow/PK/FK) and a calculated member `Summary`, rendered for a **non-administrator** with full `AddTypePermission<T>(Read, Allow)`.
  - Under DevExpress's default `SecurityDefaults.UseFastMemberPermissionCheck == true` ([SecurityDefaults.cs](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/DevExpress.ExpressApp/DevExpress.ExpressApp/Security/SecurityDefaults.cs#L77)), `SecurityQueryResultPostProcessor` ([SecurityStateManager.cs](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/DevExpress.ExpressApp.Modules/DevExpress.EntityFrameworkCore.Security/ChangeTracking/SecurityStateManager.cs#L834-L844)) calls `FastRequestProcessorCache` -> `SelectCriteriaProcessor.GetMemberCriteriaCore` ([SelectCriteriaProcessor.cs](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/DevExpress.ExpressApp/DevExpress.ExpressApp.Security/SecurityStrategy/PermissionPolicy/SelectCriteriaProcessor.cs#L732-L735)), which returns `null` -> `[]` -> `true` when `FindMember` is `null`. DevExpress therefore **never blanks** the non-public property (`Blanked == false`).
  - Meanwhile, `MayRead` line 35 calls `security.CanRead`, which goes through `PermissionRequestProcessor.TryExtractMemberPath` ([PermissionRequestProcessor.cs](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/DevExpress.ExpressApp/DevExpress.ExpressApp.Security/SecurityStrategy/PermissionPolicy/PermissionRequestProcessor.cs#L253-L259)) and returns `false` for every non-admin.
  - Line 100 (`MayRead != Blanked`) evaluates `false != false` -> `false`, so `ShowsOnlyReadable` masks every calculated member on the entity for every non-admin (fix 7 only unmasked them for administrators).
- **Fix:** Either explicitly document/accept that entities with non-public EF properties mask calculated members for non-admins (noting that for a user with *member-only* grants, DevExpress's `FastRequestProcessorCache` also fails to blank non-public properties, so masking is safer there), or in `ShowsOnlyReadable` allow a non-public EF property when `!Blanked` and the user has type/object-level Read (not merely member-only Read) on the entity.
- **Status:** `VERIFIED`

### 4. `SHOULD-FIX` — [PermissionJudge.cs](file:///C:/Projects/XafStateless/src/XafStateless.Module/Services/PermissionJudge.cs#L49) (Fix 3)
- **Concrete input:** A custom `IRequestSecurityStrategy` that does not implement `ISelectDataSecurityProvider`, calling `MayWrite(record)` where `record` belongs to an additional object space `inner` of `outer` (especially if `inner` is disposed or non-secured, or `record` is new in `inner`, where `outer.IsNewObject(record)` returns `false` because `EFCoreObjectSpace.IsNewObject` only checks `IsKnownType` on `outer` itself). Line 49 returns `security.CanWrite(space, record)` before `Owner(type.Type)` resolves the holding space or checks `IsDisposed` / `ISecuredObjectSpace`.
- **Fix:** Resolve the holding space (`holder`) and verify `holder is EFCoreObjectSpace { IsDisposed: false, DbContext: not null } ef and ISecuredObjectSpace` before checking `security is not ISelectDataSecurityProvider`, then call `security.CanWrite(ef, record)`.
- **Status:** `VERIFIED`

---

## Answers to Questions

1. **Does any of the eight fixes let someone read or write what they may not?**
   - **Yes:** Finding 1 (Fix 6, `[0]` on `CriteriaParser.Parse` silently dropping `;`-separated criteria).
   - The other seven fixes do not open a read or write leak.

2. **Does any of them refuse or mask in a common setup in which it should not? Is `IsDevExpressOwn` true for a standard `SecurityStrategyComplex` set up by `AddSecuredEFCore`, in Blazor and in the Web API?**
   - **`IsDevExpressOwn` in standard Blazor & Web API (`AddSecuredEFCore` + `UseIntegratedMode`):** **Yes, `true`** (`VERIFIED`). Both `BlazorSecurityBuilder` and `AspNetCoreSecurityBuilder` call `AddXafAspNetCoreSecurity` -> `AddXafSecurity` ([MixedAuthenticationExtensions.cs](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/DevExpress.ExpressApp/DevExpress.ExpressApp.Security/Authentication/NetCore/MixedAuthenticationExtensions.cs#L154-L166)), which registers `SecurityStrategyComplex` directly (not a proxy); `SecurityStrategyComplex` does not override `SecurityStrategy.IsGranted(IPermissionRequest)`; `CreateSelectDataSecurityCore` returns `SelectDataSecurity` for authenticated users; and `SelectDataSecurityProvider` registers `PermissionRequestProcessorWrapper` for `PermissionRequest` and `PermissionRequestProcessor` (or `PermissionRequestProcessorLogger` when `TraceLevel.Verbose`) for `ServerPermissionRequest` ([SelectDataSecurityProvider.cs](file:///C:/Program%20Files/DevExpress%2026.2/Components/Sources/DevExpress.ExpressApp/DevExpress.ExpressApp.Security/SecurityStrategy/SelectDataSecurityProvider.cs#L111-L155)). It is `false` only for unauthenticated/anonymous (`AnonymousSelectDataSecurity`/`EmptySelectDataSecurity`) or multi-tenant cross-tenant shared types (`MultiTenantReadOnlySelectDataSecurity`/`EmptySelectDataSecurity`), where falling back is intended.
   - **Unexpected masking:** Finding 3 (Fix 7) masks all calculated members for every non-admin on any entity with a non-public EF-mapped property.

3. **Is one of the error numbers in fix 2 also raised for a passing failure, where a later try would succeed?**
   - **No.** All 12 numbers (`220, 232, 241, 242, 245, 248, 517, 535, 3623, 8114, 8115, 8134`) are deterministic severity-16 arithmetic overflow, type/date conversion, `DATEADD`/`DATEDIFF` overflow, invalid floating-point operation, or divide-by-zero errors; none is raised for a transient DB/network/lock failure.

4. **Can fix 1 throw, for a strategy that is a proxy or that implements `IsGranted` explicitly?**
   - **No** (`VERIFIED` by IL/CLR semantics). Because `security` is statically typed as `IRequestSecurityStrategy`, `((Func<IPermissionRequest, bool>)security.IsGranted)` compiles to `ldvirtftn IRequestSecurity::IsGranted` + delegate creation:
     - **Explicit implementation:** resolves the interface slot to the private explicit-impl `RuntimeMethodInfo` (`DeclaringType` = implementing type != `typeof(SecurityStrategy)`), returning `false` without throwing.
     - **Proxy (`Castle.DynamicProxy`, `DispatchProxy`):** emits a CLR method implementing/overriding `IsGranted`; `Delegate.Method.DeclaringType` is the generated proxy type (!= `typeof(SecurityStrategy)`), returning `false` without throwing.
     - *(Aside: line 74 calls `data.GetRequestProcessor(request).GetType()` without `?.`, which would throw `NullReferenceException` only if a host explicitly stored `null` in `e.Processors[...]`, which already breaks `SelectDataSecurity.IsGranted`.)*

5. **Which of the eight has no test that fails without it?**
   - **No test at all:** **Fix 5** (`ReferenceEqualityComparer.Instance` on `judged`).
   - **Fixes with tested main paths but untested sub-parts:**
     - **Fix 1:** custom `ISelectDataSecurity` permissions object (`permissions.GetType() == typeof(SelectDataSecurity)`), `PermissionRequestProcessorLogger`, and `MayRead` when DB denies while host allows.
     - **Fix 2:** the 11 SQL Server error numbers other than `8134`, and a transient `SqlException` still propagating.
     - **Fix 3:** non-public constructor (`nonPublic: true` in `Lexer`) and a non-`ISelectDataSecurityProvider` strategy (`MayWrite` line 49).
     - **Fix 4:** `MayStart` with `strategy == null` / non-`IRequestSecurityStrategy` / non-secured space (and `Refill`/UI button).
     - **Fix 6:** syntax-broken criteria / invalid `##EFObject#...#` handle caught inside `try`.
     - **Fix 7:** non-public EF members (admin or non-admin) and write-only navigations.
     - **Fix 8:** disposed outer or additional object spaces.

BLOCKING: 1, SHOULD-FIX: 3, ACCEPTED-RISK: 0
