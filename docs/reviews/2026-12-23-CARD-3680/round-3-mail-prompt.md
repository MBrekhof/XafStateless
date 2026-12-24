# CARD-3680, round 3: review of the implementation of part 2 (Send email)

REVIEW ONLY. Do not change any file, run no state-changing git command, start no process and run no build or test.
Never open appsettings.Development.json or appsettings.Local.json.

Reviewed: the uncommitted change on master (git diff, plus these new files):
- src/XafStateless.Module/Services/IWorkflowMail.cs (the interface and WorkflowMailJob)
- demo/XafStateless.Demo.Blazor.Server/Services/LogWorkflowMail.cs
- tests/XafStateless.Module.Tests/WorkflowMailTests.cs
Design: docs/plans/2026-12-23-card-3680-background-step-and-email-design.md (approved, all questions answered a). Part 1, the
background step with WorkflowJobRunner, is committed as 56e1dc6 and was reviewed in round 2. For hosts: docs/integrating.md step 12.

How it works: WorkflowRuntime.Enter writes one WorkflowJobRun per recipient, with a snapshot of the placeholder values in the
shadow column Filled. The runner treats it as a job (WorkflowMailJob). A user is signed in on the scope of the job with
SignInManager.SignIn, and subject and text are rendered with their permissions. An outside address is checked against
IWorkflowMail.OutsideFields at publish and before sending.

Also in this change: PermissionJudge.IsSecured. In a host with XAF security, INonSecuredObjectSpaceFactory gives a
SecuredEFCoreObjectSpace with EnableSecurity false on its context, so the class did not tell whether a space is secured, and
WorkflowNotifications.Render with security null masked everything.

Accepted, do not report: a mail can go out twice when the answer of the server is lost; a designer can copy a value into a released
field with Set field; the list shows a fixed address and the user names to designers; users of a role are found through
PermissionPolicyRole.Users only; OAuth and multi-tenancy are not tried and documented so; a released text field that is no address
can be picked as the target and then fails when sending; a control character in a subject becomes a space.
Tests: Engine 74, Module 593, 11 browser tests pass. Not wanted: style, naming, praise, extra features. An empty findings list is
the right answer when the change is sound; do not pad.

Questions:
1. Can anybody receive a value they may not read, in subject or text, or can a value leave to an outside address that the host did
   not release? Look at Compose, OutsideProblem, Snapshot with judged false, Render, the calculated members (Live entries) and the
   default members of references.
2. IsSecured: is there a space or a moment where it says false for a space of a logged-on user, so that Render with a null strategy
   shows what it masked before? Which callers of ISecuredObjectSpace elsewhere in src have the same mistake, with a real consequence?
3. Can an address, a filled value or the text of an exception reach a place where a designer or participant reads it (Message,
   Recipient, Outcome, Argument, an XAF view, the Web API)?
4. The runner with mail rows: Take, Finish, TryAgain, an unregistered IWorkflowMail, a retry after a lost race, an exception in
   AddressOf or OutsideFields or SignIn. Can a mail go to somebody twice without a lost answer, or never without a trace?
5. WorkflowRuntime.Enter: the query for the users of a role, a role renamed after publish, a member set by an earlier effect of the same
   state, a record created in the same save. Is one slow or failing thing here able to refuse the state change of a user?
6. The validator and the environment: which wrong Send email can still be published, and which definition that was valid before is refused?
   Are MailSubject and Address copied everywhere an effect is copied, read or compared?
7. What breaks for an existing host on upgrade beyond one table and three nullable columns? Public API that changed since tag of 0.7.0.
8. Do the tests check what they claim? Name one that would still pass with the behaviour broken, and a branch without a test.
9. What can be deleted without losing behaviour the design asks for? Is a statement in docs/integrating.md step 12 wrong?

Per finding: severity (BLOCKING = data loss, a leak, stuck or repeated work, or a wrong claim; SHOULD-FIX; ACCEPTED-RISK), file and
line, the concrete case, a fix, VERIFIED or ASSUMPTION. Write findings as soon as you have them; be economical with tool calls.

The last line exactly: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
