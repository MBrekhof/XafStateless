PLAN WRITING ONLY. Do not change, create or delete any file, do not run git commands that change state, do not start
processes, builds or tests. Never open `appsettings.Development.json` or `appsettings.Local.json`. Your final message IS
the plan, in Markdown: print it complete, nothing before or after it.

# Task

You are the author of the implementation plan for CARD-3656 in this repository (XafStateless: a DevExpress XAF Blazor +
EF Core module in which end users define workflows as data, run on the Stateless library).

The owner's request, in his words: "write a plan to include a graphical designer for the stateless machine, think n8n
like (not as many features to start with)".

So: a canvas on which a workflow designer builds and edits a workflow definition by placing step nodes, dragging
connections between them and opening a node to configure it. A small first version, with later features named but not
designed. An editor is what is asked; a better read-only picture is not enough.

# Read first

- `README.md`, `docs/integrating.md`, and in `docs/plans/2026-09-25-xafstateless.md` the Design section and "Out of scope".
- Definition model: `src/XafStateless.Engine/WorkflowDef.cs`, `WorkflowValidator.cs`, `WorkflowMermaid.cs`.
- Entities: `src/XafStateless.Module/BusinessObjects/Workflow*.cs` and `src/XafStateless.Module/ModelBuilderExtensions.cs`.
- Lifecycle and guards: `src/XafStateless.Module/Services/DefinitionGuard.cs`, `DefinitionService.cs` (NewDraft copies the
  definition field by field), `DefinitionMapper.cs`, `DefinitionStore.cs`, `WorkflowPermissions.cs`.
- Controller: `src/XafStateless.Module/Controllers/DefinitionController.cs` (validates on every change and pushes the result
  to `IDefinitionValidationListener` view items).
- Today's diagram: everything in `src/XafStateless.Blazor/`, including `wwwroot/diagram.js` (not the minified file).
- Today's designer journey: `tests/XafStateless.E2E/DesignerJourneyTests.cs`. It shows how many clicks, tabs and refreshes
  adding one step takes now; that is what the canvas has to beat.
- DevExpress sources, for exact API: `C:\Program Files\DevExpress 26.2\Components\Sources` (XAF is in
  `DevExpress.ExpressApp`). DevExpress packages resolve from
  `C:\Program Files\DevExpress 26.2\Components\Offline Packages`, not from the user's NuGet cache.

# Facts already checked (2026-12-20)

- DevExpress Blazor has no diagram component.
- XAF Blazor loads the DevExtreme bundle (`devexpress.blazor.resources\26.2.3\staticwebassets\js\devextreme\dx.all.js`).
  It contains the `dxDiagram` widget, but not its engine: the widget reads `window.DevExpress.diagram` and throws E1041
  when the separate `devexpress-diagram` script is not loaded first. That script (npm `devexpress-diagram` 2.2.33,
  4.6 MB unpacked) requires a commercial DevExpress licence, and is not in the packages above.
- This repository and its packages are MIT. Every host of the packages has a DevExpress licence of its own.
- `Z.Blazor.Diagrams` 3.0.5 is the newest version on NuGet. On npm: `@xyflow/system` 1.0.2 and `@xyflow/svelte` 2.1.0 (MIT,
  updated this month), `drawflow` 0.0.60 (MIT, last changed 2024), `@joint/core` 4.3.5 (MPL-2.0).
- The packages' DevExpress range is `[26.2.3,26.3)`, .NET 10. The host runs Blazor Server; the existing scripts are plain
  files in `wwwroot`, with no bundler and no CDN.

# Constraints

- One definition model. The canvas edits the same `WorkflowDefinition` / `WorkflowState` / `WorkflowTransition` rows the
  forms edit, through the view's object space. No second format. The engine and the runtime keep their behaviour.
- The guards, validation and Publish gate keep working as they are: only a Draft can be edited; Published and Retired
  definitions are read-only on the canvas too. Nothing the canvas sends is trusted on the server.
- Every existing feature stays, the forms and the Mermaid diagram included, unless you put its removal to the owner as a
  question.
- Reuse what exists (property editors, detail views, validation messages, kind colours). No abstraction with a single use,
  no settings nobody asked for, no new rights or roles.
- Light and dark themes both work. No external network requests from the page.
- Tests in this repository: xUnit for engine and module (LocalDB), C# Playwright (NUnit) for the UI. No JavaScript test
  framework.

# What the plan must settle

Give a decision with its reason for each. Where the choice is the owner's (product behaviour, schema for hosts, a new
dependency, a licence), recommend one option and list it under the open questions.

1. The canvas technology: compare at least dxDiagram, Z.Blazor.Diagrams, an MIT JavaScript library and a small canvas of our
   own (SVG or HTML plus Pointer Events) on licence and redistribution, dependency risk, Blazor Server latency while
   dragging, dark theme, testability with Playwright, and the amount of our own code.
2. Where it lives in XAF: which view or view item, how it gets room to work in, and its relation to the Mermaid diagram that
   already sits in the same detail view.
3. Node positions: where they are stored, what happens for definitions that have none, on New version, and on a Published
   definition. Consider `DefinitionGuard`, the concurrency Touch on every child write, and the schema change for hosts
   already running the packages.
4. The edit flow between browser and object space, one operation at a time: add a node, move it, connect two nodes,
   re-route a connection, delete a node or a connection, set the initial state, configure a node or a connection. Say which
   run in the browser only and which go to the server, when a change is saved, how Cancel works, and how a form edit of the
   same definition shows up on the canvas and the reverse.
5. `Key` is the identity that transitions refer to as a string (`FromKey`, `ToKey`, `InitialStateKey`). What the canvas does
   for the key of a new node, for a renamed key, and for a deleted node's transitions.
6. Configuring a node: an XAF popup detail view, a side panel, or the existing separate tab; with effects, locked members and
   criteria editors included. Verify that the approach works with unsaved aggregated objects in the parent's object space,
   and name the XAF API you rely on.
7. Validation on the canvas: where problems of a state show, and where problems of the whole definition show.
8. Accessibility and keyboard: what the first version supports, and what stays available through the forms.
9. The scope of the first version, and an explicit list of what is left out.

# Form of the plan

Match the plans in `docs/plans/`. In this order:

1. Goal, in two or three sentences.
2. What the user sees: the first version described from the designer's side, step by step.
3. Design: the decisions above, each with its reason and the alternatives rejected.
4. Scope: in, and out for now.
5. Tasks in build order. Each has its files (create or modify, exact paths), the interfaces it produces, the tests that prove
   it, and a point at which it can be committed on its own. Start with a spike for whatever is riskiest, with a measurable
   stop criterion.
6. Risks, each with how the plan finds out early.
7. Assumptions: every claim about DevExpress, the browser or a library that you did not verify in source, marked
   UNVERIFIED, with the test or spike that settles it.
8. Open questions for the owner: numbered, one sentence each, lettered options, your recommendation marked.

Cite `file:line` for every claim about existing code. Write code only where a signature or a data shape has to be exact.
Do not estimate time. Keep it as short as a careful reader needs: no praise, no restating of this brief.
