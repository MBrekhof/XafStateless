# CARD-3680, round 1: design review

REVIEW ONLY. Do not change any file, run no state-changing git command, start no process and run no build or test.
Never open appsettings.Development.json or appsettings.Local.json.

Reviewed: docs/plans/2026-12-23-card-3680-background-step-and-email-design.md (a design, no code yet).
Key files, all in this repository:
- src/XafStateless.Engine: WorkflowMachine.cs, WorkflowValidator.cs, WorkflowDef.cs, WorkflowDryRun.cs
- src/XafStateless.Module/Services: WorkflowRuntime.cs, DefinitionGuard.cs, StateLockGuard.cs, WorkflowNotifications.cs,
  Concurrency.cs, LostRace.cs, WorkflowPermissions.cs, DefinitionStore.cs, XafWorkflowEnvironment.cs
- src/XafStateless.Module/BusinessObjects, docs/integrating.md steps 8 to 10 and the limits at the end

Intent, in the words of the product owner: a step that starts an action (like an import) and continues and/or reacts to the
outcome (yes/no or more). Plus an explicit Send email action. The module is public and used by several host applications, so
there is no single use case. It must be easy to use for administrators.

There are no earlier rounds and no assumption register. Not wanted: style, naming, praise, extra features. An empty findings
list is the right answer when the design is sound; do not pad.

Questions:
1. Take the section How it runs step by step against WorkflowRuntime (Run, Enter, RunDueTimers, Load), the guards and the
   optimistic locking. Where can work be lost, an instance get stuck for ever, or finished work be repeated beyond what the
   design admits? Try: a crash between each pair of steps, two runners, a late result, a second visit to the same state, a
   refused next state, a subject deleted while a mail is pending, several mails of one state finishing at the same moment.
2. Reusing DueUtc on the instance and RunDueTimers to continue after a Background state: does it hold, and what breaks for a
   Wait state or for existing hosts?
3. Mail: can a value reach somebody who may not read it? Look at the recipient's own rendering, the released fields for outside
   addresses, a role mail, the subject line, the stored row, and the message of a failed run.
4. Placement decides between waiting and continuing. Is there a workflow the product owner's sentence describes that this
   cannot express, or that an administrator would build wrongly without a message?
5. Is every claim about the existing code true? Name file and line for a wrong one.
6. What does an existing host notice on upgrade, before it uses anything new?
7. Is anything in the design more than the first version needs? Name what to drop.
8. Every ASSUMPTION the design depends on: name the evidence, or say none exists.

Per finding: severity (BLOCKING = data loss, a leak, stuck or repeated work, or a wrong claim the design rests on; SHOULD-FIX;
ACCEPTED-RISK), file and line, the concrete case, a fix, VERIFIED or ASSUMPTION. Write findings as soon as you have them; be
economical with tool calls.

The last line exactly: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
