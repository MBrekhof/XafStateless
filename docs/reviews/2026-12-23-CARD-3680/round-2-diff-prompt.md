# CARD-3680, round 2: review of the implementation of part 1 (background step)

REVIEW ONLY. Do not change any file, run no state-changing git command, start no process and run no build or test.
Never open appsettings.Development.json or appsettings.Local.json.

Reviewed: the uncommitted change on master (git diff, plus these new files):
- src/XafStateless.Module/Services/IWorkflowJob.cs, Services/WorkflowJobRunner.cs, BusinessObjects/WorkflowJobRun.cs,
  Controllers/WorkflowJobRunController.cs
- demo/XafStateless.Demo.Blazor.Server/WorkflowJobService.cs, Services/ImportPricesJob.cs
- tests/XafStateless.Module.Tests/WorkflowJobTests.cs, tests/XafStateless.Engine.Tests/BackgroundStateTests.cs,
  tests/XafStateless.E2E/BackgroundWorkTests.cs
Design: docs/plans/2026-12-23-card-3680-background-step-and-email-design.md (approved, all questions answered a). Its first
review and the decisions on it: docs/reviews/2026-12-23-CARD-3680/round-1-plan-out.md and round-1-plan-decisions.md.
Documentation (README, docs/integrating.md) is still being written: do not report it as missing.

Not part of this change: Send email, its two columns on the effects table, the Skipped state. They come next.

Known differences from the design:
- WorkflowJobRun has a column WorkflowWaits: the row was started by a Background state. Try again uses it.
- The filled argument is in the shadow column Filled. The record is shown by a copy of its display text, as WorkflowTask does.
- When the host stops while a job runs, the row is due again at once and the attempt is given back.
- The method that continues the workflow is WorkflowRuntime.LeaveBackground, called by the runner.

Accepted, do not report: a job can run twice after a crash; a job that ignores its cancellation holds its loop and can overlap
with its next attempt; a node with an older version that does not know a job fails its row; a rule that polls every 5 seconds.
Tests: Engine 67 and Module 550 pass. Not wanted: style, naming, praise, extra features. An empty findings list is the right
answer when the change is sound; do not pad.

Questions:
1. WorkflowJobRunner: Take, Run, Finish, Continue, Change, TryAgain. Name an interleaving of two runners, a crash, a lost race, an
   exception or a cancellation that loses work, sticks an instance for ever, repeats finished work, blocks other due rows, or
   makes a loop spin. Look at the closures that Change may call more than once.
2. WorkflowRuntime.Enter and LeaveBackground: is the row always written and handled in the same save as the state change, also on a
   retry after a lost race, for a Background state as the initial state, and after a Decision?
3. DefinitionGuard.CheckJobRuns and the JobRunId column in CheckInstances: can anybody but the runtime change a row, or delete one
   that is due? Does it break a save that was allowed before?
4. WorkflowValidator: which published definition with a Background state or a Start job can still get stuck or loop without a pause?
   Which valid definition from before this change is refused now?
5. Can a designer or a participant see a value they may not read (Message, Argument, Subject, the shadow column, the log)?
6. What breaks for an existing host on upgrade beyond one table, one nullable column and one DbSet?
7. Do the tests check what they claim? Name one that would still pass with the behaviour broken, and a branch without a test.
8. What can be deleted without losing behaviour the design asks for?

Per finding: severity (BLOCKING = data loss, a leak, stuck or repeated work, or a wrong claim; SHOULD-FIX; ACCEPTED-RISK), file and
line, the concrete case, a fix, VERIFIED or ASSUMPTION. Write findings as soon as you have them; be economical with tool calls.

The last line exactly: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
