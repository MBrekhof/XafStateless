# CARD-3673 round 2 (implementation): external review

I reviewed the uncommitted tree at `C:\Projects\XafStateless` against 2e621c1 and the DevExpress 26.2 sources. I ran nothing: "VERIFIED" means traced in source. The reported test results (59 and 433 passing) are the authors' and I did not check them.

**Verdict:** the core is sound. For snapshotted placeholders, `ReadJudge.MayRead` gives the right answer, and I found no input where it is more open than DevExpress. The gap is `IsBlanked`. It skips several kinds of stored member that DevExpress also leaves unblanked, so a calculated member can still show a denied value. Two smaller faults concern a wrong value shown as real, and a database failure that turns into a mask.

DevExpress paths are relative to `C:\Program Files\DevExpress 26.2\Components\Sources`.
- `SEC` = `DevExpress.ExpressApp\DevExpress.ExpressApp.Security\SecurityStrategy`
- `EFS` = `DevExpress.ExpressApp.Modules\DevExpress.EntityFrameworkCore.Security`
- `EFC` = `DevExpress.ExpressApp\DevExpress.ExpressApp.EFCore`

## Findings

### F1. BLOCKING: `IsBlanked` skips stored members that can still hold a denied value
**Where:** `src/XafStateless.Module/Services/ReadJudge.cs:42`, the filter `m.IsPersistent && !m.IsList && !m.IsKey`.

The filter was meant to leave out primary keys and collections of records. It leaves out more:

| Skipped member | Why the filter skips it | What DevExpress does with it |
|---|---|---|
| Mapped `List<string>`, `string[]` or `byte[]` column | `IsListType` is "any `IEnumerable` except `string`" (`DC\Internal\MemberInfoInternalHelper.cs:156`) | It is an EF `IProperty`, so it is blanked by the same faulty in-memory check as `Amount` |
| Collection of records | `IsList` | Never blanked: `CheckNavigationRead` returns at once for a collection (`EFS\Proxies\SecurityLazyLoadingInterceptor.cs`) |
| Alternate key (`HasAlternateKey`) | `IsKey` is EF's `IProperty.IsKey()`, which covers alternate keys too (`EFC\Internal\EFCoreMemberInfoInternal.cs`) | Never blanked: `GetDenySecurityProperties` skips `property.IsKey()` |
| EF complex property | `AssignInternalMemberInfo` looks only for properties and navigations, so `IsPersistent` is false (`EFC\EFCoreTypeInfoSource.cs`) | Never blanked: `GetDenySecurityProperties` walks `GetProperties()`, which has no complex properties |

**Input:**
- `public virtual List<string> Tags` is a mapped column, and `[NotMapped] string TagText => string.Join(", ", Tags)`.
- The role has Read on the type and member Deny on `Tags` with `[Buyer.ID] = CurrentUserId()`. It has no read right on users.
- The reader is the buyer. The template is `{TagText}`.

**Result:**
- DevExpress judges the deny on an empty `Buyer` and leaves `Tags` in the record.
- `MayRead(record, "TagText")` is yes and `IsBlanked` never looks at `Tags`, so the mail shows the denied tags.
- This is the `{Summary}`/`Amount` leak again with another column type.
- For the last three rows, a plain Deny without criteria is enough. Example: `LineCount => Lines.Count` with `Lines` denied and the line type readable.

It also contradicts `docs/integrating.md` ("When DevExpress left a value in that record that the recipient may not read, the placeholder is masked") and the summary on `IsBlanked`. The plan leaves lists out on purpose, but gives no reason that covers these cases. Direct placeholders such as `{Tags}` or `{Lines.Count}` are safe, because `MayRead` judges them.

**Fix:**
- Leave out only the primary key: `!type.KeyMembers.Contains(m)`.
- Treat a list whose element type is not persistent as a scalar, using the `SecuredKeyValuePairs` rule.
- Treat a denied collection of records as blanked only when it is empty. The member-grants-only role from S1 still works when the element type is unreadable.
- Mask on a denied complex property, found through `ctx.Model`.
- Add a test for a primitive collection and one for a denied collection.

**VERIFIED** (source). The demo has no such calculated member, so no existing test touches this.

### F2. SHOULD-FIX: a value the reader may see is rendered as 0 or empty, as if real
**Where:** `src/XafStateless.Module/Services/WorkflowNotifications.cs:73-75`, the live path.

The live path takes its text from the user's space, but `MayRead` now asks the database. The two can disagree the other way round: DevExpress blanked the value wrongly, and the database says the user may read it.

**Input:**
- A 0.4.x row without a snapshot, template `A={Amount}`.
- The role grants `Amount` with `[Buyer.ID] = CurrentUserId()` and has no read right on users. The reader is the buyer.

**Result:**
- On load the in-memory check fails, so `SetDefaultValue` sets `Amount` to 0.
- `MayRead` says yes, and `Stored` is true, so `IsBlanked` is not asked.
- The mail says `A=0` instead of 12.00. 0.6.0 asked `CanRead`, which gave the same wrong no, and masked.
- A `Live` placeholder that passes through a wrongly blanked reference renders empty in the same way.
- `{Summary}` then shows `Desk (0)` to a reader who may see the amount. 0.6.0 did that too.

`A_row_without_snapshot_masks_a_member_denied_by_criteria` covers only the Deny form. The matrix leaves `S=` unchecked where the reader has the right.

**Fix:** in the live path, mask a stored read when the owner's `SecuredKeyValuePairs` contains the member. A proxy's denied reference is recorded there too, once its getter has run. Add the Allow form to that test.

**VERIFIED** (source). The plan's own measurement ("the opposite three mask a value the user may read") agrees.

### F3. SHOULD-FIX: the exception filter is too wide for database failures and too narrow for criteria problems
**Where:** `ReadJudge.cs:60`.

**Too wide.** The plan says "Database errors go through". Two common ones do not:
- Without `EnableRetryOnFailure`, EF's SQL Server provider wraps a transient `SqlException` (deadlock 1205, command timeout -2) in an `InvalidOperationException` ("...likely due to a transient failure").
- SqlClient reports an exhausted connection pool as a plain `InvalidOperationException`.

Input: the count is chosen as a deadlock victim. The placeholder then masks, the dispatcher sends the mail and marks it Sent, and the reader never gets the value. It fails closed, but silently, and nothing retries.

**Too narrow.** The criteria converter throws `MissingMemberException` for a member with no CLR property (`Win\DevExpress.Data\Filtering\DynamicQuery\CriteriaToExpressionConverterInternal.cs:150`). It throws `InvalidPropertyPathException` for an unknown upcast type. Neither is in the filter, so one such permission still fails the whole mail. An example is criteria over a member added with `ITypeInfo.CreateMember`, which has no CLR property.

**Fix:**
- Walk the exception chain. Rethrow when it contains a `DbException` or `TimeoutException`; otherwise return false.
- That also catches the two converter exceptions.
- The pool timeout has no inner exception. Either recognise it separately or name it in the comment as a known limit.

**VERIFIED:** the filter, the converter's exceptions, and that the wrapper message and transient detector are in the installed EF SQL Server assemblies. **ASSUMPTION:** the exact error numbers, the pool exception type, and that DevExpress judges a `CreateMember` member in memory without error.

### F4. ACCEPTED-RISK: a denied reference that is really empty can still be told from one that is not
**Where:** `ReadJudge.cs:44-45`.

**Input:** member Deny on `Workflow` with `[Buyer.ID] = CurrentUserId()`, workflow instances readable, users not, and a calculated `Status => Workflow == null ? "not started" : "started"`.

**Result:** when DevExpress wrongly grants the read, an existing workflow masks, but an empty one shows "not started", which is the true denied value. It is one bit, and it is B3 again for references.

**Why accept it:** the null rule is what keeps calculated members working for everyone who cannot read users. A stricter rule would also mask for readers whose object criteria hide the referenced record. One sentence in the docs is enough.

**VERIFIED** (source).

### F5. ACCEPTED-RISK: a declared foreign key masks every calculated member for a member-grants-only role
**Where:** `ReadJudge.cs:42-46`.

**Input:** an entity with `public virtual Guid? BuyerID { get; set; }` beside `Buyer`, and a deny-by-default role with member Allow on `Title;Amount;Summary` only.

**Result:** `BuyerID` is denied, DevExpress never blanks a foreign key, and it is never in `SecuredKeyValuePairs`. So `{Summary}` always masks. 0.6.0 showed it.

**Why accept it:** masking is the safe side, because the value really is in the record. But the docs do not say so, and declared foreign keys are common in EF Core. Add one sentence: grant the foreign key too, or keep calculated members out of such a role's notices. `A_role_with_only_member_grants_sees_a_calculated_member` does not show this, because `PurchaseRequest` declares no foreign key.

**VERIFIED** (source).

## Answers

### 1. Round 1 findings

| Finding | Status | Evidence |
|---|---|---|
| B1 merged roles | OBSOLETE; the rejection is right | See below |
| B2 unknown member | FIXED | `ReadJudge.cs:28`. `A_member_that_no_longer_exists_masks` is real: its role has object criteria, so it reaches the case where DevExpress returns no member criteria |
| B3 denied default value | FIXED for ordinary scalars | `ReadJudge.cs:46`. `A_calculated_member_does_not_show_a_denied_default_value` sets `Amount = 0` and expects the mask. Open for the members in F1 and for null references (F4) |
| S1 keys and lists | FIXED as reported, too broadly | `ReadJudge.cs:42`. `A_role_with_only_member_grants_sees_a_calculated_member` exercises it. The exclusion causes F1; the foreign key remains (F5) |
| S2 criteria without SQL | FIXED for unmapped CLR members | `ReadJudge.cs:60`. `Criteria_the_database_cannot_judge_mask` is real and also checks that `{Title}` still renders. Incomplete for other exception types (F3) |
| S3 reference mode | FIXED | The matrix has an `allMembers` dimension, and the collection disables parallel runs and restores the static |

**B1:** round 1 assumed that DevExpress judges object and member criteria together per role. It does not. In `XafInternalCriteriaCompilerCache.GetParsedCriteriaCore` (`DevExpress.ExpressApp\DevExpress.ExpressApp\Filtering\XafCriteriaCompilerCache.cs`) the parsed object criteria are overwritten by the member criteria whenever there are any. So role 1's member criteria, `True`, pass on their own, and the record loads through role 2. That equals the merged count. It holds whether one or both roles have permissions on the type, so the rejection is wider than the one measured setup. `Two_roles_add_up_as_they_do_in_the_application` is real: it reads the name in the secured space first, then compares the notice.

### 2. A yes where the application hides the value
None found for `MayRead` itself.
- It uses the strings DevExpress's own query rewriter uses, on the runtime type.
- An unknown member is refused, and no criteria falls back to `CanRead`.
- `Render` also loads each record through a secured query first.

The remaining leaks are in `IsBlanked` (F1, F4), not here.

### 3. What `IsBlanked` misses
- **Owned types:** covered. They are navigations, so a denied non-null one masks.
- **Complex types:** missed (F1).
- **Converted values:** covered, unless the CLR type is enumerable (F1).
- **Shadow properties:** no CLR member, so an ordinary getter cannot read them. No finding.
- **Renamed column:** no effect; everything goes by property name.
- **Member mapped on a base class:** covered. If DevExpress processed the record as its base type, derived members are missing from the pairs and mask, which is safe.
- **Declared foreign key:** not missed. It masks (F5).

### 4. The caches
- **`judged`:** safe. It is created per `Render`, so one user and one moment. The key holds the record and the full criteria text, so two members share an answer only when their criteria are the same. A type that overrides `Equals` by key still names the same record.
- **`CreateSelectDataSecurity(space)`:** safe. The cache belongs to the strategy instance, is keyed by space, and is cleared at `Logon` and `Logoff`. A permission changed while the space lives is not seen, but the space's own queries use the same cached object.
- A host that passes one user's space with another user's strategy would get wrong answers. That was already so, and the docs require a matching pair.

### 5. The exception filter
Yes to both: F3. The security switch itself is restored in `finally` on every path.

### 6. New, changed and composite-key records
- **New, unsaved:** the count is 0, so it masks when there are criteria. Safe. Without criteria, `CanRead` answers.
- **Changed, unsaved:** the permission is judged on the saved row, while a live text shows the unsaved value. Only the user's own edits in that space can differ, so I see no leak.
- **Composite key:** every key member is in the filter, so it judges the right row. Only the live path reaches this. Correct by reading, untested.
- **Hardening, not counted as a finding:** if `KeyMembers` is empty (a primary key that is only a shadow property), the filter has no key and any matching row would give a yes. XAF hardly works with such a type, but `if (type.KeyMembers.Count == 0) return false;` closes it.

### 7. Setups that now mask what 0.6.0 showed
- A declared foreign key with a member-grants-only role: F5.
- Criteria without SQL form: masks the member (documented) and also any calculated member on that record (not documented).

I found no other common one. Plain type grants, object criteria and unreadable users keep their calculated members, because an unreadable reference is null.

### 8. Assumptions

| Assumption | Test |
|---|---|
| The count with DevExpress's criteria is right, in both modes | `Member_criteria_are_judged_on_the_real_record` |
| It also holds for a record a path walks to | `Criteria_on_the_referenced_record_are_judged_too` |
| Merged roles equal the application | `Two_roles_add_up_as_they_do_in_the_application`, `A_second_role_that_grants_the_member_shows_it` |
| `CurrentUserId()` and list criteria work in the count | The matrix (`Mine`, `NoSuchRole`) |
| Security is on again afterwards, also after a failure | `The_space_is_secured_again_after_a_render` |
| Tracked records are `ISecuredObject` and blanked scalars are in the pairs | `A_calculated_member_is_filled_at_render_time` (`S=Chair (0)`) |
| A blanked reference is null | `Saving_a_request_keeps_the_references_its_editor_cannot_read` |
| A failed translation is an `InvalidOperationException` or `NotSupportedException` | `Criteria_the_database_cannot_judge_mask`, unmapped CLR member only |
| Those two types never mean a database failure | None; false (F3) |
| Lists and `IsKey` members hold nothing denied | None; false (F1) |
| In the live path, a yes means the space holds the real value | None; false (F2) |
| No criteria means the record does not matter | Indirect only (`UserReaders`) |
| A host's own request processor without criteria is judged by `CanRead` | None |
| `GrantedInAllRoles`, AllowAll and ReadOnlyAll policies | None |
| Permissions declared on a base class | None |
| Composite key in the count | None |
| Soft-deleted related record | None |
| The space and the strategy belong to the same user | None; required by the docs |

BLOCKING: 1, SHOULD-FIX: 2, ACCEPTED-RISK: 2
