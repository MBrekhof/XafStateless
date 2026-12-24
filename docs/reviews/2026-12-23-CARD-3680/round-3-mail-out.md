# CARD-3680, round 3: Gemini (gemini-4-neon-high)

Reviewer output, unedited except that links are relative.

## Findings

1. **BLOCKING** — [WorkflowCommand.cs](../../../src/XafStateless.Module/Controllers/WorkflowCommand.cs#L58) (`VERIFIED`)
   - **Case:** `SpaceFor` guards against unsecured object spaces in a secured host with `if (securityConfigured && space is not ISecuredObjectSpace)`. In a host with XAF security, a non-secured space from `INonSecuredObjectSpaceFactory` is a `SecuredEFCoreObjectSpace` (`is ISecuredObjectSpace` is `true`, `EnableSecurity` is `false`). Passing it to `WorkflowCommand.Caller(app, os, typeof(Subject))` (directly or as an additional object space of a `NonPersistentObjectSpace`) bypasses `SpaceFor`; `WorkflowRuntime.Load` then reads the subject unsecured (bypassing Read permissions/scopes on `Decide`, `Start`, `Fire`, `Available`, `Outcomes`).
   - **Fix:** Check `if (securityConfigured && !PermissionJudge.IsSecured(space))`.

2. **BLOCKING** — [integrating.md](../../../docs/integrating.md#L629) and [integrating.md](../../../docs/integrating.md#L23-L24) (`VERIFIED`)
   - **Case:** Step 12 says *"Skip this step when no workflow uses Start job or Send email"* ([L629](../../../docs/integrating.md#L629)), which contradicts item 3 in the same section (*"A host needs the update also when it uses none of this"*, [L677](../../../docs/integrating.md#L677)): without the schema update, `DefinitionStore.Read` fails on `MailSubject`/`Address` for every definition. Step 1 ([L23-L24](../../../docs/integrating.md#L23-L24)) also lists only `WorkflowJobRuns` and `JobRunId`, omitting `MailSubject` and `Address` on `WorkflowEffects` (and still says *"seven workflow tables"*).
   - **Fix:** State in step 12 that item 3 (DbSet + schema update) applies to every upgrading host and only items 1, 2, and `IWorkflowMail` are optional; add `MailSubject` and `Address` on `WorkflowEffects` to step 1.

3. **SHOULD-FIX** — [WorkflowRuntime.cs](../../../src/XafStateless.Module/Services/WorkflowRuntime.cs#L256), [WorkflowJobRunner.cs](../../../src/XafStateless.Module/Services/WorkflowJobRunner.cs#L187), [PermissionJudge.cs](../../../src/XafStateless.Module/Services/PermissionJudge.cs#L117), [WorkflowNotifications.cs](../../../src/XafStateless.Module/Services/WorkflowNotifications.cs#L195), [SubjectWorkflowController.cs](../../../src/XafStateless.Module/Controllers/SubjectWorkflowController.cs#L143) (`VERIFIED`)
   - **Case:** The remaining `ISecuredObjectSpace` checks also misclassify a non-secured `SecuredEFCoreObjectSpace` (`EnableSecurity = false`):
     - In `WorkflowRuntime.Load` and `WorkflowJobRunner.TryAgain`, host code constructing `WorkflowCaller` with a non-secured space from `INonSecuredObjectSpaceFactory` and `Security: null` (documented as allowed in step 6: *"A plain, non-secured object space needs no strategy"*) is wrongly refused with `"requires write access to it"`.
     - In `PermissionJudge.Owner` (and `WorkflowNotifications.Holds`), if a user's secured `EFCoreObjectSpace` has an `AdditionalObjectSpace` that is a non-secured `SecuredEFCoreObjectSpace`, `Owner` accepts it as secured and `Subject(own, ...)` loads a record hidden by the user's Read permissions instead of returning `null`, so `WorkflowMailJob.Compose` fails to `Skip` the mail (revealing the record exists and sending fixed text).
   - **Fix:** Use `PermissionJudge.IsSecured(...)` at all five sites; in `WorkflowRuntime.Load` and `WorkflowJobRunner.TryAgain`, also refuse when `c.Security != null && !PermissionJudge.IsSecured(c.Secured)` so a mismatched caller fails closed; in `WorkflowNotifications.Holds`, require `PermissionJudge.IsSecured(s)` on additional spaces when `security != null`.

4. **SHOULD-FIX** — [WorkflowNotifications.cs](../../../src/XafStateless.Module/Services/WorkflowNotifications.cs#L102-L106) (`VERIFIED`)
   - **Case:** `Snapshot(..., judged: false)` returns early before checking `Temporary(os, r.Owner, r.Member)`. If an earlier `RunAction` in the same state creates a related entity with a database-generated IDENTITY key and links it to the subject before an outside `SendEmail` referencing that key (or its FK), `Snapshot` stores EF Core's negative temporary key (e.g. `-2147482647`) in `Filled` and sends it to the external recipient.
   - **Fix:** Check `reads.Any(r => Temporary(os, r.Owner, r.Member))` before the `if (!judged)` shortcut and store `new("", [], Live: true)` when true.

5. **SHOULD-FIX** — [IWorkflowMail.cs](../../../src/XafStateless.Module/Services/IWorkflowMail.cs#L121) and [WorkflowRuntime.cs](../../../src/XafStateless.Module/Services/WorkflowRuntime.cs#L356) (`VERIFIED`)
   - **Case:** `XafWorkflowEnvironment.Placeholder()` (`\{([^{}]+)\}`) matches across `\n`. `CheckEffect` checks `MailSubject` and `Value` separately via `BadPlaceholder`, but `OutsideProblem` concatenates `$"{effect.MailSubject}\n{effect.Value}"`. A valid outside email with literal `{` in `MailSubject` and literal `}` in `Value` (e.g. `MailSubject = "Ref {"`, `Value = "42}"`, `OutsideFields = []`, `Target = "@fixed"`) extracts a phantom placeholder `"\n42"` and is refused at publish and send. `WorkflowRuntime.Enter` does the same concatenation for `Snapshot`, writing a bogus cross-line entry into `Filled`.
   - **Fix:** Extract placeholders from `MailSubject` and `Value` separately in `OutsideProblem`, and pass separate templates (or placeholder names) to `Snapshot`.

6. **SHOULD-FIX** — [IWorkflowMail.cs](../../../src/XafStateless.Module/Services/IWorkflowMail.cs#L69-L73) and [IWorkflowMail.cs](../../../src/XafStateless.Module/Services/IWorkflowMail.cs#L94-L97) (`VERIFIED`)
   - **Case:** `Compose` queries `WorkflowNotifications.Subject(own, type, context.SubjectId)` on line 94, then `Message` calls `WorkflowNotifications.Render` twice (subject and text), each creating a new `loaded` dictionary and issuing another `own.GetObjects(...)` query. If the record is deleted or the user loses Read access between line 94 and either `Render` call, `Render` returns all placeholders as `*******` and `Compose` sends the mail (full of `*******` or half-masked) instead of skipping it.
   - **Fix:** Pass the already-loaded `subject` and shared `loaded` cache from `Compose` into `Render` (eliminating both the race and two redundant DB queries per internal mail).

7. **SHOULD-FIX** — [WorkflowMailTests.cs](../../../tests/XafStateless.Module.Tests/WorkflowMailTests.cs#L272-L279) (`VERIFIED`)
   - **Case:** `An_outside_mail_uses_the_values_of_that_moment_and_never_shows_the_address` mutates only `SupplierEmail` after `Sent(...)` and never mutates `Title` or asserts `sent.Text`, so it would still pass if outside-mail subject/body placeholders rendered live from the DB instead of the snapshot. Also, explicit design requirements—including a deleted record failing with `"the record does not exist any more"` ([IWorkflowMail.cs](../../../src/XafStateless.Module/Services/IWorkflowMail.cs#L65))—have no test.
   - **Fix:** Mutate `Title` after `Sent(...)` and assert `sent.Text` in that test; add tests for deleted records, `Live` calculated members and reference default members in user mail, and `OutsideProblem` failing on a host-released unreadable/nonexistent field.

8. **ACCEPTED-RISK** — [PermissionJudge.cs](../../../src/XafStateless.Module/Services/PermissionJudge.cs#L123-L125) (`VERIFIED`)
   - **Case:** `PermissionJudge.Fits` ([L139-L146](../../../src/XafStateless.Module/Services/PermissionJudge.cs#L139-L146)) and DevExpress's own internal security-off queries temporarily set `ISecurityEnabledOption.EnableSecurity = false` on a logged-on user's `DbContext`. During that moment, `IsSecured(space)` returns `false`, so a re-entrant `WorkflowNotifications.Render(note, space, null)` on the same `DbContext` (e.g. from an EF interceptor or custom criteria patcher during `GetObjectsCount`) would render unmasked instead of masking as before.
   - **Fix:** None required unless re-entrancy on a user's `DbContext` during a count query is expected; otherwise distinguish non-secured spaces at creation rather than via the mutable `EnableSecurity` flag.

9. **ACCEPTED-RISK** — [WorkflowRuntime.cs](../../../src/XafStateless.Module/Services/WorkflowRuntime.cs#L418) vs [IWorkflowMail.cs](../../../src/XafStateless.Module/Services/IWorkflowMail.cs#L89) (`VERIFIED`)
   - **Case:** On default SQL Server CI collation, a role renamed only in casing after publish (e.g. `"Desk"` -> `"desk"`) still matches in `Recipients` (SQL `=`), creating one `Pending` row per user, while `Compose` checks `RoleNames(user).Contains(target)` ordinally and marks every row `Skipped` (`"the user no longer has the role 'Desk'"`) instead of a single `Failed` row (`"had no active users"`). Fails closed; no leak.
   - **Fix:** Filter `r.Name == effect.Target` case-sensitively in memory after selecting `(r.Name, u.ID, u.UserName)`, or keep as accepted risk.

10. **ACCEPTED-RISK** — [IWorkflowMail.cs](../../../src/XafStateless.Module/Services/IWorkflowMail.cs#L113) (`ASSUMPTION`)
    - **Case:** `OneLine` ([L110](../../../src/XafStateless.Module/Services/IWorkflowMail.cs#L110)) strips `'\u2028'` and `'\u2029'`, whereas `IsAddress` checks only `!text.Any(char.IsControl)` before `MailAddress.TryCreate`. Because `\u2028`/`\u2029` are not `char.IsControl` and .NET's `MailAddress` allows non-ASCII Unicode, an address containing `\u2028`/`\u2029` may pass `IsAddress`.
    - **Fix:** Reject `c is '\u2028' or '\u2029'` in `IsAddress` to match `OneLine`.

---

## Answers to Questions

1. **Permission leaks / unreleased outside values:**
   - No direct leak found in `Compose`, `OutsideProblem`, `Snapshot(judged: false)`, `Render`, `Live` calculated members, or reference default members in single-DbContext hosts: `OutsideProblem` checks `released.Contains(path, Ordinal)`, `FirstUnreadable`, rejects persistent references (`member.MemberTypeInfo is { IsPersistent: true }`), calculated members (`!h.IsPersistent`), and collections (`h.IsList`) at both publish and send; internal mail signs in via `SignIn`, verifies `PermissionJudge.IsSecured(own)` and `Subject(own)` before sending, and delegates both subject and text to `WorkflowNotifications.Render` (where `Live` calculated members check `MayRead` + `ShowsOnlyReadable`, and default members of references are snapshotted with their own `Read` entries or rendered `Live` if calculated/missing).
   - Two edge gaps: **Finding 3** (a non-secured `AdditionalObjectSpace` in a multi-DbContext host lets `Subject(own)` return an unreadable record instead of skipping) and **Finding 6** (TOCTOU between `Subject(own)` on L94 and the two `Render` queries can send an all-`*******` mail after deletion/revocation).

2. **`IsSecured` and other `ISecuredObjectSpace` callers:**
   - **False on a logged-on user's space:** Only while `ISecurityEnabledOption.EnableSecurity` is temporarily toggled to `false` on that `DbContext` (during `PermissionJudge.Fits` or DevExpress's own security-off queries; **Finding 8**).
   - **Other callers in `src/` with real consequences:**
     - [WorkflowCommand.cs:58](../../../src/XafStateless.Module/Controllers/WorkflowCommand.cs#L58) (`SpaceFor`): security bypass (**Finding 1**).
     - [WorkflowRuntime.cs:256](../../../src/XafStateless.Module/Services/WorkflowRuntime.cs#L256) (`Load`) and [WorkflowJobRunner.cs:187](../../../src/XafStateless.Module/Services/WorkflowJobRunner.cs#L187) (`TryAgain`): wrongly refuse non-secured spaces with `Security: null` (**Finding 3**).
     - [PermissionJudge.cs:117](../../../src/XafStateless.Module/Services/PermissionJudge.cs#L117) (`Owner`): accepts a non-secured `AdditionalObjectSpace` as secured (**Finding 3**).
     - [SubjectWorkflowController.cs:143](../../../src/XafStateless.Module/Controllers/SubjectWorkflowController.cs#L143) (`MayStart`): same check, low impact on standard DetailViews.

3. **Data / address / exception leakage into visible fields, views, or Web API:**
   - Clean. Field addresses and filled values stay in the shadow column `Filled` (no CLR/XAF member). `WorkflowJobRun.Recipient` stores only the field syntax (`[SupplierEmail]`), usernames, or fixed addresses (all accepted). `Argument` and `MailSubject` store unfilled templates. `Message` never contains exception text (only `ex.GetType().Name` + `RunId`, or fixed refusal texts naming the field/role, never the address). Participants have no permissions on `WorkflowJobRun`, and `WorkflowInstance` has no navigation to `WorkflowJobRun` (so `AllMembers` does not expose it).

4. **Runner with mail rows (`Take`, `Finish`, `TryAgain`, unregistered `IWorkflowMail`, lost races, exceptions):**
   - `Take`: handles unregistered `IWorkflowMail` (`"this application does not send mail"` -> `Failed`, `DueUtc = null`), lost race retries via `Change` then loops to the next due row, exhausted attempts fail cleanly.
   - `Finish`: maps `Failed` -> `Failed`, `Skipped` -> `Skipped`, `Sent` -> `Done`, and `DueUtc = null` (`waiting` is always `null`). (Minor inefficiency: `RunNextAsync` still calls `Continue` for finished mail rows, opening 3 no-op object spaces per mail.)
   - `TryAgain`: works on `Failed` mail rows (`WorkflowWaits == false`); resets state/attempts/dueUtc and reuses the stored `Filled` snapshot.
   - Exceptions in `AddressOf`, `OutsideFields`, or `SignIn`: caught by `WorkflowJobRunner.Run`, logged, masked to type+RunId in `Message`, retried on the 1/5/30/120m schedule, then `Failed`.
   - No path sends twice without a lost answer (or `SendAsync` ignoring cancellation past `TimeLimit + Slack` = 3 min), and no path silently drops a mail without a `WorkflowJobRun` row (`Recipients` always returns >= 1 row; `DefinitionGuard` blocks deleting rows while `DueUtc != null`).

5. **`WorkflowRuntime.Enter`:**
   - Role query: single SQL query on `PermissionPolicyRole.Users` filtered by `IsActive`, excluding soft-deleted rows via EF global filter; see **Finding 9** for case-only rename.
   - Role renamed after publish: `Recipients` gets 0 users -> writes 1 row with `UserId = null`, state change succeeds, runner marks row `Failed` (`"the role '...' had no active users"`).
   - Earlier effect in same state: effects run in `Order` on `x.Subject`, so `Snapshot`, `Recipients` (`@Member`), and `Display` see values written by earlier effects.
   - Record created in same save: Guid-keyed records (including `WorkflowInstance` on initial-state `SendEmail`) work; IDENTITY-keyed records created by an earlier `RunAction` work for internal mail (`Live: true`) but break for outside mail (**Finding 4**).
   - Can a slow/failing thing refuse the user's state change? `IWorkflowMail` and `SignIn` never run in `Enter`. Only (a) a throwing calculated-property getter referenced by a placeholder, (b) a `@Member` user member removed from the subject class after publish (`User()` throws `InvalidOperationException`, same as `Notify`), or (c) a missing `ConfigureXafStateless()` (`Filled` shadow column) can refuse the state change.

6. **Validator, environment, and `MailSubject`/`Address` propagation:**
   - Wrong `SendEmail` still publishable: `\u2028`/`\u2029` in a fixed address (**Finding 10**); control-char-only non-whitespace `MailSubject` (e.g. `"\u0001"` becomes empty after `OneLine`, trivial).
   - Previously valid definition refused: none in normal C#, except the theoretical case of a subject declaring a user member literally named `@fixed` (`EffectDef.UserMember("@fixed")` now returns `null`, breaking `Task`/`Notify` to `@fixed`); and valid outside `SendEmail` with `{` in subject and `}` in body is falsely refused (**Finding 5**).
   - `MailSubject` and `Address` are copied/read/compared everywhere: `EffectDef` record equality, `DefinitionMapper.ToDef`, `DefinitionMapper.ToDraft`, `DefinitionService.NewDraft`, `DefinitionStore.Read`, `WorkflowRuntime.Enter`, `WorkflowMailJob.Compose`.

7. **Upgrade breaks since 0.7.0 (`c821cfe`) beyond 1 table + 3 nullable columns:**
   - **Binary-breaking (source-compatible on recompile) public signature changes** (new optional parameters):
     - `DefinitionService` ctor (`+ WorkflowJobCatalog? = null, IWorkflowMail? = null`)
     - `XafWorkflowEnvironment` ctor (`+ WorkflowJobCatalog? = null, IWorkflowMail? = null`)
     - `DefinitionEdit.Connect` (`+ WorkflowJobCatalog? = null`)
   - **Behavioral / UI changes on upgrade:**
     - `WorkflowNotifications.Render(note, nonSecuredFromFactory, null)` now renders unmasked instead of masked (matches step 9 docs).
     - `EffectDef.UserMember("@fixed")` now returns `null` (was `"fixed"`); `EffectDef.ToString()` includes `MailSubject` and `Address`.
     - New `WorkflowJobRun` DbSet + `Background work` navigation item (visible to Admins immediately, Designers after Updater); `Background`, `StartJob`, `SendEmail` appear in designer dropdowns; `WorkflowEffect.Value` becomes a 3-row memo (`[ModelDefault("RowCount", "3")]`) for all effect kinds; `WorkflowEffect.Target` gains `[ImmediatePostData]`.
     - Additive only (non-breaking): `IWorkflowEnvironment.JobOutcomes` (DIM), `IStringLookupSource.LookupValues(string, HostLookups)` (DIM), `HostLookups`, `IWorkflowJob`, `WorkflowJobCatalog`, `WorkflowJobRunner`, `IWorkflowMail`, `WorkflowMailMessage`, `WorkflowJobRun`, `JobRunState`.

8. **Tests:**
   - **Tests that still pass with broken behaviour:**
     - `WorkflowMailTests.An_outside_mail_uses_the_values_of_that_moment_and_never_shows_the_address` ([L272-L279](../../../tests/XafStateless.Module.Tests/WorkflowMailTests.cs#L272-L279)) — never mutates `Title` after `Sent` and never asserts `sent.Text` (**Finding 7**).
     - `WorkflowMailTests.A_mail_server_that_stays_away_fails_after_five_attempts_and_can_be_tried_again` ([L222-L238](../../../tests/XafStateless.Module.Tests/WorkflowMailTests.cs#L222-L238)) — never verifies `DueUtc` or that the row isn't due before each pause (would pass with 0/1-minute pauses).
     - `BackgroundWorkTests.A_workflow_sends_mail_to_those_who_may_read_the_record` ([L132-L191](../../../tests/XafStateless.E2E/BackgroundWorkTests.cs#L132-L191)) — never checks `LogWorkflowMail` output (would pass if `approver` received masked `*******` text).
   - **Untested branches:**
     - Deleted record -> `"the record does not exist any more"` ([IWorkflowMail.cs:65](../../../src/XafStateless.Module/Services/IWorkflowMail.cs#L65))
     - Corrupt `Filled` snapshot ([IWorkflowMail.cs:66](../../../src/XafStateless.Module/Services/IWorkflowMail.cs#L66))
     - No `ISecurityStrategyBase` registered ([IWorkflowMail.cs:88](../../../src/XafStateless.Module/Services/IWorkflowMail.cs#L88))
     - `SignInManager.SignIn` failing ([IWorkflowMail.cs:105](../../../src/XafStateless.Module/Services/IWorkflowMail.cs#L105))
     - `OutsideProblem` rejecting a host-released unknown or unreadable (`[Browsable(false)]`/secret) field ([IWorkflowMail.cs:123-124](../../../src/XafStateless.Module/Services/IWorkflowMail.cs#L123-L124))
     - `WorkflowValidator` role-name conflict with `@fixed` or `[Field]` ([WorkflowValidator.cs:70](../../../src/XafStateless.Engine/WorkflowValidator.cs#L70))
     - `Live` calculated member and reference default member in `WorkflowMailTests`, inactive `@Buyer` at `Enter`, and exceptions from `AddressOf`/`OutsideFields`.

9. **Deletable code & wrong statements in `docs/integrating.md` step 12:**
   - **Deletable:** Almost nothing in `src/` is dead. In [WorkflowMailTests.cs:213](../../../tests/XafStateless.Module.Tests/WorkflowMailTests.cs#L213), `.Replace("Desk: 12,", "Desk: 12.")` is dead (`Walk` formats with `InvariantCulture`). In [WorkflowNotifications.cs:96](../../../src/XafStateless.Module/Services/WorkflowNotifications.cs#L96), the `bool judged = true` parameter could be removed (outside mails would just store unused `Reads` and automatically fix **Finding 4**, at the cost of reading composite-keyed referenced entities live instead of snapshotted).
   - **Wrong statement in step 12:** Yes — *"Skip this step when no workflow uses Start job or Send email"* ([integrating.md:629](../../../docs/integrating.md#L629)) contradicts item 3 ([integrating.md:677](../../../docs/integrating.md#L677)), and step 1 ([integrating.md:23-L24](../../../docs/integrating.md#L23-L24)) omits `MailSubject` and `Address` (**Finding 2**). Also, step 12's statement that placeholders *"take the values of the moment the state was entered"* ([L697](../../../docs/integrating.md#L697)) has the same calculated-member (`Live`) exception as step 9 (which the next paragraph points to).

BLOCKING: 2, SHOULD-FIX: 5, ACCEPTED-RISK: 3

