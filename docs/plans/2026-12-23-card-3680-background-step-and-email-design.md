# CARD-3680: background step and Send email

Status: approved by Martin on 2026-12-24, all four questions answered with the proposal (a). Both parts are built.
Reviewed once by Gemini and revised
after it; the revision was not reviewed again (`docs/reviews/2026-12-23-CARD-3680/`).

## What it adds

Today everything a workflow does happens inside the save of the state change. That suits setting a field, not work that
takes minutes or can fail for outside reasons: an import, a call to another system, a mail.

- Effect **Start job**: starts a piece of work the host application registered, after the save.
- Effect **Send email**: sends a mail, after the save.
- State kind **Background**: the workflow waits here for its job and leaves by the job's outcome.

| Effect | On a Background state | On any other state |
|---|---|---|
| Start job | The workflow waits, then follows the exit named after the outcome | The workflow continues at once; a failure only shows in the list of background work |
| Send email | The workflow does not wait for the mail | The same |

Examples:

- `Importing` (Background, Start job `import-prices`) with the exits `Done` to `Check result`, `Rejected` to
  `Correct file` and `Failed` to `Ask administrator`. A Send email on the same state can tell somebody that it started.
- `Ordered` (Manual, Send email to the supplier): the mail leaves, the request is simply in Ordered.
- A button that sends a mail and moves on is a transition to a state with Send email. A button that sends a mail and
  **stays** (a reminder) needs a Decision state with one exit back. The entry effects of the state it returns to then run again.

A workflow does not wait for a mail because there is little to learn: a mail server accepting it does not mean it arrived.
See question 1.

## In the designer

- **Start job**: Target is picked from the registered jobs. Value is an optional argument with `{Member}` placeholders, as
  for Run action.
- **Send email**: Target is picked from: the requester, the subject's user members (`@Buyer`), roles, the text fields the host
  released as an address (`[ContactEmail]`), or "Fixed address", which shows an Address field. Subject and text take
  placeholders.
- Drawing an exit from a Background state on the canvas names it after the first outcome that has no exit yet, instead of
  `Next`. The transition form hides Criteria, Required role and Order for it.
- The dry run needs no change: its path takes outcomes as it takes task outcomes.

Validation at publish refuses:

- a Background state without exactly one Start job;
- an outcome without an exit, an exit that is no outcome, or an exit with criteria or a role. A condition goes in a Decision
  state after it. The message lists the outcomes;
- Start job on a state of another kind that has an exit named after one of the job's outcomes. The likely mistake is a
  forgotten Kind: the outcomes would show as buttons and the real outcome would be ignored;
- an unregistered job, or a placeholder that Notify would refuse;
- a transition from a Background state to itself, and a loop of only Background and Decision states: it would repeat the work
  without pause. A retry loop needs a Wait, a Task or a Manual state in it;
- mail to an outside address when the host does not allow it, or with a field the host did not release (below).

## For the host

A job:

```csharp
public interface IWorkflowJob
{
    string Name { get; }                                  // what the designer picks
    IReadOnlyList<string> Outcomes => ["Done"];           // "Failed" always exists besides these
    TimeSpan TimeLimit => TimeSpan.FromMinutes(15);
    int MaxAttempts => 3;
    Task<WorkflowJobResult> RunAsync(WorkflowJobContext context, CancellationToken cancellation);
}
public sealed record WorkflowJobResult(string Outcome, string? Message = null);   // designers can read Message
public sealed record WorkflowJobContext(Guid RunId, int Attempt, Type SubjectType, Guid SubjectId, string Argument, IServiceProvider Services);
```

- Registered like an action: `services.AddSingleton<IWorkflowJob, ImportPricesJob>()`.
- `Services` is a scope of its own. The job opens its own object space and saves its own work. It is trusted host code and
  runs without a user, unless it signs one in.
- Field locks of the Background state apply to the job. To change the subject, let the next state do it (Set field or Run
  action), in the same save as the transition.
- **A job can run twice**: after a crash, or when saving its result failed. A job that ignores the cancellation can even
  overlap with its next attempt. `RunId` is the same on every attempt, so a job can recognise work it already did.

Sending mail:

```csharp
public interface IWorkflowMail
{
    string? AddressOf(ISecurityUser user);                       // null: this user has no address
    Task SendAsync(WorkflowMailMessage mail, CancellationToken cancellation);   // To, Subject, Text, RunId
    IReadOnlyCollection<string>? OutsideFields(Type subjectType) => null;       // null: no mail to outside addresses
}
```

The module takes no mail package. The demo gets an implementation that writes to the log. Without a registered
`IWorkflowMail`, a definition with Send email cannot be published. A mail gets 2 minutes and 5 attempts.

Running the work: the host calls `WorkflowJobRunner.RunNextAsync(cancellation)` in a loop. It takes one piece of due work and
returns false when there was none. A `BackgroundService` or a job system such as Hangfire both work. The loop needs nothing
else; the timer for Wait states stays separate. A long import would hold up the mails behind it, so the demo runs a few of these
loops side by side.

## Who gets to read what in a mail

Everything here holds for the subject line as well as the text.

- **A user of the application** (requester, user member, each active user of a role): rendered with that user's own
  permissions, as `WorkflowNotifications.Render` does for Notify. What they may not read shows as `*******`. A role gives one
  row and one mail per user, so a retry never sends again to those who already got it.
- Just before sending, the user must still be active, still have the role (for a role mail), and be able to read the record.
  Otherwise nothing is sent and the row becomes Skipped: a mail full of `*******` would still tell that the record exists.
- **An outside address** (a field or a fixed address) has no permissions to check. The host therefore releases fields per
  class through `OutsideFields`, the address field included. An empty list allows fixed text to a fixed address only; null,
  the default, allows no outside mail at all.
  - A path is released exactly as written: `Supplier` does not release `{Supplier.Iban}`. Calculated members are refused.
  - The list is checked at publish and again before sending. A field withdrawn in between fails the mail, without retry.
  - It guards against mistakes, not against a hostile designer, who can copy a value into a released field with Set field.
- An address in a field or a fixed address always counts as outside, also when it happens to be a colleague's.
- Subject and address are checked before sending: exactly one address, no line breaks.
- First version: plain text, no attachments, no cc.

Notify stays as it is. Hosts that already mail their notifications keep doing so.

## How it runs

One new table, `WorkflowJobRun`, one row per job or per mail: instance, state key, job name, argument or mail as written (with
its placeholders unfilled), recipient, state (Pending, Done, Failed, Skipped), attempts, `DueUtc`, outcome, message, whether the workflow waits for it, created and
finished. Filled values and a customer's address go in a shadow column, as with the notification snapshot.

One new column on the instance, `JobRunId`: the row the instance is waiting for. Entering a Background state sets it, entering
any state clears it first. So a row from an earlier visit never counts.

`DueUtc` on the row says when the runner must look at it again; empty means never.

1. **Enter the state.** The row is written in the same save as the state change, due at once. No save, no work. Placeholders
   take the values of that moment.
2. **Take.** The runner picks a due Pending row and saves attempts + 1 and `DueUtc` = now + time limit + 1 minute. When two
   runners pick the same row, the optimistic lock lets one win; the other takes the next row. A row that has used all its
   attempts is not run again but goes to step 4 as Failed.
3. **Run**, outside any transaction, cancelled at the time limit.
4. **Record the result**, only if the row is still Pending and taken by this attempt; a later result is ignored and logged. An
   exception makes the row due again after 1, 5, 30 or 120 minutes, or Failed after the last attempt. A finished row that an
   instance waits for falls due again after a minute, in case step 5 is not reached; any other finished row gets an empty `DueUtc`. Losing a race here repeats only the save, never
   the work.
5. **Continue the workflow**, right after step 4, as a separate command by "system": only if the instance's `JobRunId` is
   this row. The same save empties the row's `DueUtc`. If the command is refused (the next task has no user, for example), the
   row becomes due again a minute later and a warning is logged, as for a Wait state today. The runner also finds rows here
   that a crash left between 4 and 5. The finished work is never repeated for this.

Details:

- A crash during step 3 leaves the row Pending until its `DueUtc` passes. A host that stops in an orderly way gives the attempt
  back and makes the row due at once.
- The job returns `Failed` itself when trying again is pointless.
- An outcome without an exit (the job changed after publish) or a job that is no longer registered ends as `Failed`, with the
  reason in the message. The workflow does not get stuck on it.
- `AddressOf` is asked when sending, not during the user's save. A user without an address, an empty member, an inactive user
  or an empty role is a Failed row with that reason, without retry. So is a mail whose record has been deleted.
- A mail server that accepts a mail but does not answer in time leads to a second mail. That cannot be excluded.

## What people see

- The record shows the caption of the Background state, without buttons.
- A list **Background work** (Workflow navigation group): record, job or recipient, state, attempts, message, times.
- The message never holds the text of an exception: a mail server's answer often contains the customer's address. It names the
  kind of failure and the row's id; the full text goes to the application log. Only a job's own `Message` is shown as given.
- **Try again** on a Failed row no instance waits for, such as a mail. For a job on a Background state the workflow has
  already left by `Failed`, and its next state decides what happens.

## Guards and permissions

- Rows and `JobRunId` are changed by the runtime only, enforced by `DefinitionGuard` as for tasks; Try again is a runtime
  command. A row that is Pending or that an instance waits for cannot be deleted.
- `GrantDesigner` gets Read on the table and the list. Participants get nothing. Try again needs Write on the row, which
  only administrators have until a host grants it.
- Not for a Middle Tier host, for the same reason as the notification snapshot.

## What changes in the code

- **Engine**: `StateKind.Background` and the two effect kinds, appended (stored as numbers), and the validator rules. It learns
  a job's outcomes through `IWorkflowEnvironment`, as a new member with a default body. The machine and the dry run stay as
  they are.
- **Module**: the entity, the runner, the job catalog, the two interfaces, `WorkflowRuntime.Enter`, the guard, permissions, the
  lookups, the appearance rules, and `Render` made usable for a mail row. `RunDueTimers` stays as it is.
- **Definition storage**: two nullable columns on the effects table (mail subject, fixed address), copied by `NewDraft`, the
  mapper and `DefinitionStore`.
- **Blazor**: exit names on the canvas, colour and text of the new kind, two fields on the effect form, the list.

**What an existing host notices on upgrade**, before using anything new: one DbSet to add and the schema update to run
(one table, three nullable columns; without them reading a definition fails), an empty Background work list for administrators and
designers, and the new kinds in the designer's lists. Published definitions and running instances are untouched. A runner loop
is needed only when a definition uses the new effects.

## Proved before building on it

Signing in as the recipient from a background service, with `SignInManager.SignIn` in a scope of its own (docs 404929) and without
an HTTP request. Tried on 2026-12-24 against the demo's real startup, once with password sign-in and once with only Windows sign-in
registered: the object space had the rights of that user, also for a user without any login record and with 24 sign-ins side by
side; an inactive user was refused. The first took 375 ms, the next 3 to 15 ms. So `IWorkflowMail` needs no sign-in method.
Not tried: OAuth and multi-tenancy.

## Order of work

1. Background state, Start job, the runner, the list. Usable on its own.
2. Send email, starting with the sign-in proof.

Checks that decide whether it works, on a real database: two runners on one row; a crash before and after the result is
saved; a crash on the last attempt; a late result; a refused next state that must not repeat the work; a second visit to the
same state under a stopped clock; a role mail where one of three fails and one may not read the record; masking in subject and
text; a withdrawn outside field; no address in the message. Then a browser test that draws and publishes the import example.

## Not in this version

- Cancelling running work, progress in per cent.
- Completion from outside, such as a payment that arrives later. Step 4 is the place where it would connect (XSM-030 asks for
  the same).
- Effects on a transition, which would make the reminder button simpler.
- An HTTP step with stored credentials, starts on a schedule or on a change, history per record. They come after this.
- Import itself: that belongs in a package of its own, which can register a job here.

## Decided here, open to veto

- The kind of the state decides between waiting and continuing; there is no separate setting.
- Outcomes are a fixed list from the job, not free text, so publish can check that each has an exit.
- Work runs without a user, as the timer does.
- One table for jobs and mails.

## Questions, all decided: a (Martin, 2026-12-24)

1. **Should a workflow be able to wait for a mail and react when it fails?** (a) No, a failed mail shows in the list, with Try
   again; (b) yes, Send email also works as the job of a Background state. Proposal: **a**. With b a mail to a role makes one
   state wait for many mails, for an answer that only says the server accepted them.
2. **May someone leave a Background state while the job is running?** (a) No, it ends by itself, at the latest after its
   last attempt; (b) a Cancel exit. Proposal: **a**. With b the work may still finish after the record has moved on.
3. **Who may see why background work failed?** (a) Designers and administrators, in the list; (b) also the participants of
   the record. Proposal: **a** now, b together with the history per record.
4. **A fixed outside address typed by the designer:** (a) allowed as soon as the host allows outside mail for that class;
   (b) only addresses from a list the host supplies. Proposal: **a**, because the released fields already limit what can leave.
