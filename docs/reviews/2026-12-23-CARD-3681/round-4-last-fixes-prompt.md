# CARD-3673 and CARD-3681 round 4: the fixes made after the last review rounds

REVIEW ONLY. Do not change any file, run no state-changing git command, start no process and run no build or test.
Never open appsettings.Development.json or appsettings.Local.json.

## What is reviewed

- Repo C:\Projects\XafStateless, commit 4644917 (master; later commits touch only documents).
- File: src/XafStateless.Module/Services/PermissionJudge.cs, whole. Callers: src/XafStateless.Module/Services/WorkflowNotifications.cs,
  src/XafStateless.Module/Services/WorkflowRuntime.cs (method Load), src/XafStateless.Module/Controllers/SubjectWorkflowController.cs
  (methods Refill and MayStart).
- Diff of that file since the last reviewed state: docs/reviews/2026-12-23-CARD-3681/round-4-last-fixes.diff.
- Tests: tests/XafStateless.Module.Tests/NotificationRenderTests.WriteCriteria.cs and NotificationRenderTests.MemberCriteria.cs.
- Earlier decisions: docs/reviews/2026-12-23-CARD-3681/round-3-blind-decisions.md and
  docs/reviews/2026-12-22-CARD-3673/round-3-blind-decisions.md.
- DevExpress 26.2 sources: C:\Program Files\DevExpress 26.2\Components\Sources.

## What the code is for

Since DevExpress 26.1.7, CanRead and CanWrite judge criteria in memory on a record in which a reference the user may not read is
empty. PermissionJudge lets the database judge them, for what a workflow mail may show and for who may start or fire a workflow.

## The fixes nobody has reviewed

From CARD-3681 round 3:
1. IsDevExpressOwn: a host that replaces the strategy's IsGranted, the permissions object or a processor is asked itself. For
   writing its answer stands alone; for reading the criteria and the host must both say yes.
2. FromDatabase: SQL Server errors caused by a value (division by zero, conversion, overflow) count as criteria that cannot be
   judged, so the answer is no, and no exception.
3. Blank criteria count as none; stand-ins may have a non-public constructor; a strategy that is no ISelectDataSecurityProvider is
   asked through CanWrite.
4. SubjectWorkflowController.MayStart is a method of its own.

From CARD-3673 round 3:
5. The cache compares records by reference.
6. Lexer: criteria that name a fixed record get a stand-in that holds only the key; parsing happens inside the try.
7. ShowsOnlyReadable masks a calculated member when DevExpress wrongly emptied a reference; EF members that are not public.
8. Owner: the object space that holds the type itself, an additional one included.

## Accepted, do not report (unless a fix makes one worse; then say how)

- A host's criteria patcher or interceptor runs while the security switch is off for the count.
- A host that replaces DevExpress's own check keeps DevExpress's fault for writing.
- A calculated member whose getter reads on into another record. Middle Tier is unsupported.

## Questions

1. Does any of the eight fixes let someone read or write what they may not?
2. Does any of them refuse or mask in a common setup in which it should not? Is IsDevExpressOwn true for a standard
   SecurityStrategyComplex set up by AddSecuredEFCore, in Blazor and in the Web API?
3. Is one of the error numbers in fix 2 also raised for a passing failure, where a later try would succeed?
4. Can fix 1 throw, for a strategy that is a proxy or that implements IsGranted explicitly?
5. Which of the eight has no test that fails without it?

## Finding format

Per finding: severity (BLOCKING: a leak, more open than the spec, or a wrong claim the change rests on; SHOULD-FIX;
ACCEPTED-RISK), file and line, the concrete input that goes wrong, a fix, and VERIFIED or ASSUMPTION. Not wanted: style, naming,
praise, later features. An empty findings list is the right answer when the fixes are sound; do not pad.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
