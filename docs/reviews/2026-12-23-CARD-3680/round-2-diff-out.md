# CARD-3680, round 2: Gemini (gemini-4-neon-high)

Reviewer output, unedited except that links are relative.

### Findings

1. **BLOCKING — `Take` ignores `Change`'s return value and runs stale `work` if the row disappears before a `LostRace` retry (repeats finished work)**
   - **Where:** [WorkflowJobRunner.cs](../../../src/XafStateless.Module/Services/WorkflowJobRunner.cs#L61-L80), [WorkflowJobRunner.cs](../../../src/XafStateless.Module/Services/WorkflowJobRunner.cs#L193-L203) (same closure pattern in `TryAgain`, [WorkflowJobRunner.cs](../../../src/XafStateless.Module/Services/WorkflowJobRunner.cs#L168-L175))
   - **Concrete case:** Runner A and Runner B both query due `Pending` row `R` (`WorkflowWaits == false`). Runner A enters `Change` attempt 1, assigns `work = new(id, job, 1, ...)`, and returns `true`. Before Runner A commits, Runner B takes `R`, completes the job (`State = Done`, `DueUtc = null`), and an administrator deletes `R` (allowed by `DefinitionGuard` once `DueUtc == null`). Runner A's `CommitChanges` hits `LostRace`. On attempt 2, `os.GetObjectByKey<WorkflowJobRun>(id)` returns `null` (soft-deleted), so line 199 short-circuits without calling the closure; `work = null` at line 63 never runs. `Change` returns `false`, which `Take` discards; line 80 returns attempt 1's stale `work`, and `RunNextAsync` executes the job again on an already-finished, deleted row without a claim. In `TryAgain`, the same `GetObjectByKey == null` retry after a concurrent delete returns the stale `refusal` from attempt 1 (`"the workflow has already continued after this work failed"`) instead of `"the background work does not exist"`.
   - **Fix:** Have `Take` only return `work` when `Change` returns `true` (which also resolves Finding 3 if finished rows are claimed via `DueUtc`), or clear `work = null` inside `Change` before `GetObjectByKey` / check `Change`'s bool return. In `TryAgain`, reset `refusal` before each `Change` attempt (or let `Change` distinguish missing vs declined).
   - **Status:** VERIFIED

2. **BLOCKING — `TryAgain` resets `Attempts` to `0`, allowing a late result from a pre-`TryAgain` hung attempt to overwrite the active retried run**
   - **Where:** [WorkflowJobRunner.cs](../../../src/XafStateless.Module/Services/WorkflowJobRunner.cs#L121), [WorkflowJobRunner.cs](../../../src/XafStateless.Module/Services/WorkflowJobRunner.cs#L173)
   - **Concrete case:** A fire-and-forget job (`WorkflowWaits == false`) hangs on attempt 1 past `TimeLimit + Slack` (ignoring cancellation) and the row eventually reaches `Failed`. An administrator runs `TryAgain`, which resets `State = JobRunState.Pending` and `Attempts = 0`. A runner takes the row for the new run (`Attempts` becomes `1`, `State == Pending`). The old hung attempt 1 (`work.Attempt == 1`) then completes or throws: `Current(run, work)` checks `run.State == JobRunState.Pending && run.Attempts == work.Attempt` (`Pending && 1 == 1`), which passes. The stale pre-`TryAgain` result is saved onto the row, and when the real retried attempt finishes, its result is ignored as too late.
   - **Fix:** Validate a monotonic claim token in `Current(run, work)` that `TryAgain` never resets—for example, capture `run.OptimisticLockField` right after `Take`'s commit into `Work` and require `run.OptimisticLockField == work.LockVersion` (no schema change, works under a stopped clock), or keep a monotonic `Claim` counter.
   - **Status:** VERIFIED

3. **SHOULD-FIX — `Take` does not advance `DueUtc` when picking a finished due row to continue, letting concurrent runners pile onto it and block other due rows**
   - **Where:** [WorkflowJobRunner.cs](../../../src/XafStateless.Module/Services/WorkflowJobRunner.cs#L58-L66), [WorkflowJobRunner.cs](../../../src/XafStateless.Module/Services/WorkflowJobRunner.cs#L138-L158)
   - **Concrete case:** When a row is `Done` (or `Failed`) with `DueUtc <= now`, `Take` sets `work = new(id)` and returns `false` without updating `DueUtc`. While Runner 1 is in `Continue` → `LeaveBackground`, that row remains the minimum `DueUtc <= now`. Other loops (the demo runs 3 side by side) query `OrderBy(r => r.DueUtc).FirstOrDefault()`, pick the same row instead of taking other due rows behind it, and invoke `LeaveBackground` concurrently (re-running the next state's `Enter`/`RunAction` before commit). If a racing runner exhausts `LostRace` retries and executes `Continue`'s `Change` (`run.DueUtc = Now + Refused`), it bumps `run.OptimisticLockField` and can force Runner 1's `LeaveBackground` commit into a `LostRace` too.
   - **Fix:** In `Take`, when `run.State != JobRunState.Pending`, advance `run.DueUtc = now + Refused` and return `true` from the closure so only one runner wins the optimistic lock; other loops immediately move to the next due row, a crash during `Continue` retries after `Refused`, and `LeaveBackground` still clears `run.DueUtc = null` in the transition save.
   - **Status:** VERIFIED

4. **SHOULD-FIX — `DefinitionGuard.CheckJobRuns` skips property-modification checks whenever `GCRecord` is set to nonzero**
   - **Where:** [DefinitionGuard.cs](../../../src/XafStateless.Module/Services/DefinitionGuard.cs#L267-L276)
   - **Concrete case:** `Deletion(e)` is true for any `Modified` entry where `GCRecord` is modified to a nonzero `int`, and line 271 guards the modified-property check with `!Deletion(e)`. A non-runtime caller can overwrite any column on a finished row (`DueUtc == null` in DB)—including `Message`, `Outcome`, `Argument`, `Attempts`, or the shadow column `Filled`—in the same save that sets `GCRecord != 0` (soft-delete). Likewise, on an already soft-deleted row loaded with `IgnoreQueryFilters()`, setting `GCRecord` to another nonzero value passes both checks because `RawSql.Rows` filters `GCRecord = 0` and returns empty.
   - **Fix:** On every `Modified` `WorkflowJobRun` outside `RuntimeScope` (deletion or not), reject any modified property other than `LockField` and (when `Deletion(e)`) `GCRecord`, plus `Reference(Instance).IsModified`. For deletions, read `Id, DueUtc` from `RawSql.Rows` and reject if any deleted id is missing from live rows or has `DueUtc != null`.
   - **Status:** VERIFIED

5. **SHOULD-FIX — `The_job_gets_a_scope_of_its_own_and_runs_without_the_runtimes_write_permit` would still pass if the job received no scope of its own**
   - **Where:** [WorkflowJobTests.cs](../../../tests/XafStateless.Module.Tests/WorkflowJobTests.cs#L35-L43), [WorkflowJobTests.cs](../../../tests/XafStateless.Module.Tests/WorkflowJobTests.cs#L371-L387)
   - **Concrete case:** The test registers only singletons (`INonSecuredObjectSpaceFactory`, `TimeProvider`, `ILogger`) and only resolves `INonSecuredObjectSpaceFactory` from `context.Services`. Removing `await using var scope = scopes.CreateAsyncScope();` in `WorkflowJobRunner.Run` and passing the outer scope or root `IServiceProvider` directly would still pass this test.
   - **Fix:** Register a scoped `IDisposable`/`IAsyncDisposable` service in the test container, resolve it from `context.Services` inside `job.Do`, and assert it is a per-run instance that is disposed when `RunNextAsync` finishes.
   - **Status:** VERIFIED

6. **SHOULD-FIX — Untested branches**
   - **Where:**
     - [WorkflowJobRunner.cs](../../../src/XafStateless.Module/Services/WorkflowJobRunner.cs#L70) (`type == null`, missing subject class) and [L94](../../../src/XafStateless.Module/Services/WorkflowJobRunner.cs#L94) (`job.RunAsync` returning `null`)
     - [WorkflowJobRunner.cs](../../../src/XafStateless.Module/Services/WorkflowJobRunner.cs#L149-L157) (non-`IUserFriendlyException` in `Continue`, and `Continue` clearing `DueUtc` when `Instance.JobRunId != runId`)
     - [WorkflowJobRunController.cs](../../../src/XafStateless.Module/Controllers/WorkflowJobRunController.cs#L20-L51) (`Try again` execution, multi-select, `AllowEdit`/`AllowNew` — no unit test; E2E only asserts the button is absent for Designer)
     - [WorkflowRuntime.cs](../../../src/XafStateless.Module/Services/WorkflowRuntime.cs#L67-L80), [L344-L351](../../../src/XafStateless.Module/Services/WorkflowRuntime.cs#L344-L351) (`Background` as initial state, `Background` entered after a `Decision`, `Background` → `Background`, and `StateLockGuard` refusing a job's edit to a locked subject field)
     - [WorkflowValidator.cs](../../../src/XafStateless.Engine/WorkflowValidator.cs#L146) (2-state `Background` → `Background` loop without a `Decision`)
   - **Fix:** Add focused tests for the high-risk paths above (initial `Background` state, `Background` after `Decision`, locked field write from a job, `Continue` non-`IUserFriendlyException` / `NotWaiting` `DueUtc` cleanup, and `WorkflowJobRunController`'s `Try again` execution).
   - **Status:** VERIFIED

7. **SHOULD-FIX — Unused code that can be deleted**
   - **Where:** [IWorkflowJob.cs](../../../src/XafStateless.Module/Services/IWorkflowJob.cs#L48) (`WorkflowJobCatalog.Empty`), [StringMultiLookupPropertyEditor.cs](../../../src/XafStateless.Blazor/Editors/StringMultiLookupPropertyEditor.cs#L16-L40) (`jobNames` wiring)
   - **Concrete case:** `WorkflowJobCatalog.Empty` is not referenced anywhere (`DefinitionService` and `XafWorkflowEnvironment` use `WorkflowJobCatalog? = null`). `StringMultiLookupPropertyEditor` is only used by `WorkflowState.LockedMembers`, which never consumes `jobNames` (and `IStringLookupSource` already provides the 3-argument `LookupValues` overload).
   - **Fix:** Remove `WorkflowJobCatalog.Empty` and revert the `jobNames` changes in `StringMultiLookupPropertyEditor.cs`.
   - **Status:** VERIFIED

---

### Direct answers to Questions 2, 4, 5, 6 (no defects found)

- **Q2 (`WorkflowRuntime.Enter` / `LeaveBackground`):** Verified sound. Every path (`Start` with initial `Background`, `Fire`, `Decide`, `RunDueTimers`, `LeaveBackground`, `Decision` chains, and `LostRace` retries) runs in a single fresh command object space and commits once; `BaseObject.ID` is generated client-side before commit so `instance.JobRunId = run.ID` and `run.Instance = instance` commit together without a circular FK.
- **Q3 (existing saves):** `CheckInstances`'s column offsets for `JobRunId` and `InstanceRequesterColumns` match `RawSql.Rows` and do not break previously allowed saves. (Guard hole on soft-deleting `WorkflowJobRun` is Finding 4.)
- **Q4 (`WorkflowValidator`):** Verified sound. `Loop(Decision, Background)` + self-loop + `finishers` + `WaitMinutes > 0` + exact outcome/exit matching + no criteria/role on `Background` exits leave no published `Background`/`StartJob` graph that can loop without a pause or get stuck statically. All new rules only fire for `StateKind.Background` or `EffectKind.StartJob`, so no previously valid definition is refused.
- **Q5 (leaks):** Verified sound for both `GrantParticipant` (no Read/Navigate on `WorkflowJobRun`) and `GrantDesigner`: `Argument` stores only the unfilled template; filled values stay in the shadow column `Filled`; `Message` stores only sanitized failure categories + `RunId` (never `ex.Message`) or the job's own `WorkflowJobResult.Message`; `Subject` matches `WorkflowTask.Subject` via `Display(x)`; full exception text and `ImportPricesJob`'s `context.Argument` go to `ILogger` only.
- **Q6 (upgrade impact):** Nothing breaks beyond the one table (`WorkflowJobRuns`), one nullable column (`WorkflowInstances.JobRunId`), and `DbSet<WorkflowJobRun>`. All new constructor parameters (`DefinitionService`, `XafWorkflowEnvironment`, `DefinitionEdit.Connect`) and interface methods (`IWorkflowEnvironment.JobOutcomes`, `IStringLookupSource.LookupValues`) are optional/defaulted, and `AddXafStateless()` registers `WorkflowJobCatalog` and `WorkflowJobRunner` with no extra host registrations required unless a definition uses jobs.

BLOCKING: 2, SHOULD-FIX: 5, ACCEPTED-RISK: 0

