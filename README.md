# XafStateless

End users define workflows as data in a DevExpress XAF app. They add states, draw transitions and choose what each
state does from a small set of step types (a human task, a timed wait, an automatic decision, work in the background, a notification, a mail,
setting a field), without a developer or a deployment. Definitions are **versioned**: a draft is edited and **validated before
publish**, and running work stays on the version it started on. The published definition runs on the
[Stateless](https://github.com/dotnet-state-machine/stateless) state-machine library. **Fields can be locked per
state**, in the UI and again at save. The **diagram is generated from the same definition** that runs, so the picture
cannot drift from the behaviour.

![The published v2 of the purchase-request workflow, drawn from its definition and colored by step type](docs/screenshots/diagram-v2-landscape.png)

*The demo's purchase-request workflow (v2), drawn from the same definition that runs: Draft is a manual step, Approval
and Finance are human tasks, Amount check decides automatically, Cooling-off waits a minute before large orders.*

The designer validates as you edit: a problem with a state shows on that state, in red in the States list and in the
diagram; problems of the definition as a whole (for example "no state is Final") are listed under the diagram. Publish
and Dry run stay disabled until everything is fixed.

A workflow can be drawn as well as filled in: the **Design** tab of a definition shows the steps as boxes and the actions
as arrows. Add a step, drag it, drag from its dot to the next step to connect them, double-click to configure. The lists
next to it show the same unsaved work, and one Save or Publish stores all of it.

![The Design tab: three steps connected by dragging](docs/screenshots/designer-canvas.png)

Step by step, in the demo: [create a workflow](docs/scenarios/create-a-workflow.md),
[modify a workflow](docs/scenarios/modify-a-workflow.md) and [send an email](docs/scenarios/send-an-email.md).

## Compared with XAF's StateMachine module

XAF's built-in StateMachine module was checked against the DevExpress documentation ([113713](https://docs.devexpress.com/eXpressAppFramework/113713), [113714](https://docs.devexpress.com/eXpressAppFramework/113714) and [113715](https://docs.devexpress.com/eXpressAppFramework/113715)).

| | XAF StateMachine | XafStateless |
|---|---|---|
| Who defines states | Runtime rows, but each state is a *marker value* of an enum or reference property on the class | End users, as rows keyed by a string. No enum and no code change |
| What a state *does* | Nothing: transitions are toolbar Actions plus Conditional Appearance | A fixed set of step types that users configure and developers extend |
| Waiting / timers | None | The Wait step, fired by a per-minute runner |
| Human tasks | None | The Task step, whose outcomes are the outgoing triggers |
| Safe editing | Edits apply live to running objects | Draft → Published → Retired; running work stays pinned to its version |
| Validation | None | While editing and again at publish: reachability, a way out, no stuck wait, no automatic loop, and criteria, role and field checks; a problem with a state is marked on that state, the rest are listed as messages |
| Lock fields per state | Yes: `StateAppearance`, UI only | Yes: locked in the UI and refused at save |
| Diagram | None | Mermaid, generated from the definition that runs: colored by step type, problems in red, a request's current state highlighted, optional details (roles, wait durations, locked fields, criteria) |

## Architecture

[![Architecture: engine, XAF module, Blazor UI and the host](docs/architecture/architecture-light.png)](docs/architecture/xafstateless-architecture.html)

There are three layers:
- `XafStateless.Engine` is pure .NET and depends only on Stateless. It holds the definition records, the validator, the
  machine builder, the dry run and the Mermaid export.
- `XafStateless.Module` is the XAF / EF Core module. It holds:
  - the entities;
  - the guards: immutability, and runtime-owned rows and field locks;
  - the publish lifecycle;
  - the runtime: start, fire, decide, timers, effects and background work;
  - the controllers.
- `XafStateless.Blazor` holds the lookup editors, the diagram and the Design tab's canvas.

`demo/` is a small XAF Blazor host. Open the linked HTML for the interactive version of the diagram above, with light
and dark themes.

## Screenshots

| | |
|---|---|
| ![Designer editing v2: the new 'finance' state has no way out, so its row and its diagram state are red and Publish is disabled](docs/screenshots/designer-live-validation.png) | ![An approver deciding a task](docs/screenshots/task-decide-action.png) |
| While editing v2: Finance has no way out yet, so it is red in the list and the diagram, and Publish is disabled | A human task: the outcomes are the state's outgoing triggers |
| ![A locked field refused at save](docs/screenshots/field-lock-refused.png) | ![A request after its timed wait](docs/screenshots/request-laptop-ordered.png) |
| Amount is locked in Approval: an edit that races the transition is refused at save | A 5,000 request went through the Cooling-off wait by itself; the Set field step checked Ordered |
| ![A request's workflow with its current state highlighted](docs/screenshots/instance-diagram-current-state.png) | |
| A request's workflow, drawn from the version it runs on, current state highlighted | |

More screenshots are in [`docs/screenshots/`](docs/screenshots/).

## Status

Proof of concept, feature-complete for the demo:
- the engine, validator, dry run and Mermaid export;
- versioned definitions with publish-time validation;
- the runtime, with Task, Wait, Decision, Notify, Set field, Increment and Run action steps; Notify addresses a role or the
  requester (the user who started the workflow); Increment counts attempts for a Decision to limit; Run action runs a
  host-registered action in the transition's commit, for records other than the subject;
- background work: a Start job effect runs a job of the host after the save; a Background state waits for it and leaves by its
  outcome, with attempts, a time limit and a list of what ran and what failed. A Send email effect mails users (each with only
  what they may read), or an outside address with only the fields the host released
  ([for administrators](docs/scenarios/send-an-email.md), [for developers](docs/integrating.md#send-email));
- per-state field locks;
- the permission matrix;
- entry screens: a page opened from the navigation (lookup, checkboxes, a list of subjects) whose Start action starts the
  workflow on each selected subject, through the user's secured object space;
- the designer: Target Type picked from the workflow subject classes, validation while editing (problem states in red in
  the list and the diagram, Publish and Dry run gated), the diagram with zoom, portrait/landscape, details toggle (roles,
  wait durations, locked fields, criteria) and colors by step type;
- the Design tab: add, move, connect, reconnect, rename and remove steps and actions on a canvas with pan and zoom, by mouse
  or keyboard; positions are stored and copied to a new version. No undo: leaving without saving discards the changes.

Coverage:
- Engine and module: unit and LocalDB tests (`dotnet test XafStateless.slnx`).
- The designer journey: one end-to-end Playwright test against the running demo (`tests/XafStateless.E2E`). It creates
  v2 with a new Finance step, sees Publish disabled and the step marked until it has a way out, and shows that a v2
  request passes Finance while a v1 request started earlier does not. A second test picks the target type of a new
  definition.
- Diagram labels: `DiagramMarkupTests` in the same project loads the shipped diagram scripts into a blank page (no demo
  needed: `dotnet test tests\XafStateless.E2E --filter FullyQualifiedName~DiagramMarkupTests`) and checks that markup in
  a caption, trigger, role, criteria or locked member draws as text, light and dark.
- The canvas: `CanvasTests` draws, configures and publishes a workflow in the demo without opening a tab or pressing Refresh;
  `CanvasScriptTests` loads the canvas script into a blank page (no demo needed). `DefinitionPartTests` covers the popups.
- Background work: `BackgroundWorkTests` draws a workflow that waits for the demo's `import-prices` job and follows two outcomes, and one that
  sends mail to roles, a field and a fixed address.
- The scenarios: `ScenarioTests` follows the three pages in [docs/scenarios](docs/scenarios) step by step and takes their
  pictures (`scenario-*.png`; copy them to `docs/screenshots` after a change).

Host trial: the module was added to a second XAF host (its own job framework, Hangfire, Web API) by following
[docs/integrating.md](docs/integrating.md), with no module change; results and findings are in
[docs/host-trial.md](docs/host-trial.md). Packages: see [docs/integrating.md](docs/integrating.md) §1.

## How to run

Requirements: Windows, the .NET 10 SDK, SQL Server LocalDB (`(localdb)\mssqllocaldb`), and DevExpress 26.2.3 packages
on the NuGet feed.

From the repository root, in PowerShell:

```powershell
dotnet build XafStateless.slnx

cd demo\XafStateless.Demo.Blazor.Server\bin\Debug\net10.0
# first run only: create and seed the XafStatelessDemo database
.\XafStateless.Demo.Blazor.Server.exe --updateDatabase --forceUpdate --silent --environment Development
.\XafStateless.Demo.Blazor.Server.exe --urls http://localhost:5000 --environment Development
```

Open http://localhost:5000. The seeded users all have empty passwords:

| User | Role | Try |
|---|---|---|
| `designer` | WorkflowDesigners | Workflow > Workflow Definition > purchase-request > **New version**, edit, **Validate**, **Publish**, **Dry run** |
| `approver` | Approvers | Purchase Request > New > **Start workflow** > **Transition** Submit; Workflow Task > **Decide**; **Start requests**: pick a workflow and several requests, **Start** |
| `small` | SmallRequests | Purchase Request: reads every request, changes those below 1000; on the others **Start workflow** and **Transition** are hidden |
| `Admin` | Administrators | all data and the designer actions (holds no Approvers role, so no tasks to decide) |

The seeded `purchase-request` v1 runs Draft → Approval (a task for Approvers; Amount locked) → Amount check → Ordered.
Amounts over 1000 go through a one-minute Cooling-off wait first.

To start over, drop the database, then rerun the `--updateDatabase` line:

```powershell
sqlcmd -S "(localdb)\mssqllocaldb" -Q "ALTER DATABASE XafStatelessDemo SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE XafStatelessDemo"
```

### Tests

From the repository root:

```powershell
dotnet test XafStateless.slnx                  # engine + module (LocalDB)

# E2E: needs a freshly seeded database and the demo running on http://localhost:5000 (see above)
dotnet build tests\XafStateless.E2E
powershell -File tests\XafStateless.E2E\bin\Debug\net10.0\playwright.ps1 install chromium   # once
dotnet test tests\XafStateless.E2E
```

To keep your own `XafStatelessDemo` data, give the E2E run its own catalog: put
`"--ConnectionStrings:ConnectionString=Data Source=(localdb)\mssqllocaldb;Integrated Security=SSPI;MultipleActiveResultSets=True;Initial Catalog=XafStatelessE2E"`
**first** on both demo exe lines (seed and run), and drop `XafStatelessE2E` instead before each run. After the switches
`--updateDatabase --forceUpdate --silent` it is read as the value of `--silent` and ignored, and the seed updates
`XafStatelessDemo`.

The E2E test is not part of the solution, so `dotnet test XafStateless.slnx` runs without the demo. It writes a
screenshot per step to `tests/XafStateless.E2E/screenshots/` (gitignored). The base URL and user names are in
`tests/XafStateless.E2E/appsettings.e2e.json`.

## Using it in your own app

See **[docs/integrating.md](docs/integrating.md)**. It covers:
- the module references;
- the DbContext: DbSets, `UseOptimisticLock()`, and the two guards;
- `AddXafStateless()` and the Mermaid script tags;
- role seeding and subject classes;
- the timer and notification delivery;
- background work and sending email;
- the limits.

## License

MIT. See [LICENSE](LICENSE).
