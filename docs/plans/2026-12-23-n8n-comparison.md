# n8n compared with XafStateless, and what to add first

Status: analysis; the direction is agreed, nothing is built. The first step is worked out in
`2026-12-23-card-3680-background-step-and-email-design.md`. The table was reviewed once by Gemini; the order below was chosen after that.

## The difference that explains the rest

XafStateless moves **one record** through **states** (a purchase request waits for approval). n8n moves **data** through
**steps** (get these 500 rows, reshape them, send them there). An import is the second kind: before it runs there is no
record to put in a state.

## Where n8n is ahead

| Area | n8n | XafStateless today | Matters for simple admin work |
|---|---|---|---|
| Connectors | Its site claims 2,000+ integrations; generic HTTP and database nodes | None. A host developer writes an `IWorkflowAction`; external calls must go through an outbox the host builds | High |
| Import and file handling | Reads CSV, XLS, XLSX, ODS, JSON, HTML, PDF and more; FTP and mailbox nodes | None | High |
| What starts a flow | Schedule, webhook, form, mailbox, app event | A user presses Start, or host code calls `WorkflowRuntime.Start` | High |
| Mapping data | Per-node field mapping with the real data of the previous step next to it; filter, merge and remove duplicates on a set of rows | On one record: Set field with a criteria expression, Increment, rule sets (`RunRules`); `{Member}` in texts. Nothing for a set of rows | High |
| Run history | Every run, with input and output per step | Current state plus the decided tasks and notifications; no list of the steps a record went through | High |
| Failure handling | Retry per node, error branch, error workflow, rerun of a failed execution | A refused command commits nothing; a refused timer is retried each tick and logged. Nothing the user can see or rerun | High |
| Credentials | Encrypted store, OAuth; a shared credential can be used without being seen (paid plans) | None | Needed as soon as a connector exists |
| Testing a flow | Run one step on real or pinned data | Dry run of a path with assumed criteria answers | Medium |
| Templates, moving a flow between systems | Template library, workflows as JSON | No export or import of a definition | Medium |
| Loops over items, sub-workflows, merging branches | Yes | No (a rework loop between states works; fork/join is parked as XSM-030) | Low |
| Small lookup tables without a schema change | Data tables | No (a business class) | Low |
| Code steps, AI agents and an AI workflow builder | Yes | Design note only (`docs/ai-assist.md`) | Low for now |
| Scale-out | Queue mode with workers | Timer is safe on several nodes, the notification dispatcher is not | Low |

## Where XafStateless is ahead (keep this)

- It works inside the application: XAF permissions per record, field locks per state enforced at save, the state change and
  its effects in one database transaction.
- Human tasks per role or per user, inside the application. n8n has approval messages and forms, not a task list on the
  application's roles.
- Validation of the whole definition before publish, and published versions that cannot be changed. (Running work staying on
  its version is probably no difference: n8n's docs do not say, a third-party guide says a waiting run keeps its stored copy.)
- No second server, no second user administration.

## Options

A. **Import data, as a guided screen.** Pick a file, pick the target class, match columns to fields (proposed by name), see
   the rows that would fail and why, import. The mapping is saved under a name for the next file.
B. **Background step.** A workflow step that runs a host job outside the transaction, with retry, and leaves by Done or
   Failed. The base for every external call.
C. **HTTP step with a credential list.** Needs B.
D. **Triggers**: start a workflow when a record is created or changes, or on a schedule.
E. **History**: one row per step a record went through, shown on the record.
F. **Run n8n next to the application** for connectors: XAF calls an n8n webhook, n8n writes back through the XAF Web API.
   Licence: allowed for internal use; in a product shipped to others, end users may not build or
   configure workflows without a commercial agreement. It adds a server, a second login and a tool that is too technical for
   most end users.

## Order: B first

This repository is a module for many applications, so there is no single use case to build for. What every host is missing is
the base under the others: work that runs after the save, is retried, and has an outcome the workflow can follow.

1. **B, the background step**, with **Send email** as its first built-in use.
2. **E, history** per record: once steps run by themselves, people need to see what happened.
3. **D, automatic starts**, on a schedule or when a record changes.
4. **C, an HTTP step** with stored credentials, when a host needs it.

**A, importing files, belongs in a package of its own.** It adds nothing to the workflow engine, and files bring their own
endless detail (dates, decimals, encodings). XAF's documentation has no import feature, only export and Smart Paste for one
record, so it is worth having. Such a package can register its import as a job for the background step. Starting a workflow
per imported row would be a commit of its own per record, so a failure halfway leaves half of the file started.

F stays the answer for exotic connectors.

Not recommended: turning the state engine into a general data-flow engine. That rebuilds n8n, and its canvas is a tool for
technical users.
