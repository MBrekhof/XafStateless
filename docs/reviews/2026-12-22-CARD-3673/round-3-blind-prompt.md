# CARD-3673 round 3 (blind): a workflow mail must not show a value its reader is denied

REVIEW ONLY. Do not change any file, run no state-changing git command, start no process and run no build.
Never open appsettings.Development.json or appsettings.Local.json.
This is a blind round: do not open the other files in docs/reviews/2026-12-22-CARD-3673 or docs/reviews/2026-12-23-CARD-3681.

## What is reviewed

- Repo C:\Projects\XafStateless, uncommitted working tree against master 2e621c1.
- Diff: docs/reviews/2026-12-22-CARD-3673/round-3-blind.diff.
- Key files: src/XafStateless.Module/Services/ReadJudge.cs (new), src/XafStateless.Module/Services/WorkflowNotifications.cs,
  the tests NotificationRenderTests.cs and NotificationRenderTests.MemberCriteria.cs, docs/integrating.md.
- What the repo is: an EF Core workflow module for DevExpress XAF, shipped as NuGet packages to XAF hosts. A dispatcher in the
  host calls WorkflowNotifications.Render once per recipient; the text goes out by mail. The in-app list calls it too.
- DevExpress 26.2 sources: C:\Program Files\DevExpress 26.2\Components\Sources.

## The problem

Since DevExpress 26.1.7, security.CanRead(space, record, member) judges criteria in memory on a record in which a reference
the user may not read is empty, so criteria such as [Buyer.ID] = CurrentUserId() get the wrong answer, both ways. DevExpress
blanks values in the secured space with the same faulty judgement. The change lets the database judge the criteria instead.

## Accepted for now, do not report (unless this change makes one worse; then say how)

- CanWrite has the same fault in WorkflowRuntime.cs: CARD-3681, next.
- The DevExpress faults themselves: CARD-3675 and CARD-3676. Middle Tier is unsupported: CARD-2810.
- A calculated member whose getter reads on into another record is not covered; a denied reference that is really empty shows
  as empty; a reference reassigned to an unreadable record masks what the notice named before (all documented).

## Scope

The diff. Not wanted: style, naming, praise, later features. An empty findings list is the right answer when the change is
sound; do not pad.

## Questions

1. Is there an input for which a recipient gets a value they may not read?
2. Is there a common setup in which a recipient no longer gets a value they may read?
3. Can the security switch stay off, or be off while something other than the count runs (other threads, lazy loading,
   nested queries, an exception)?
4. Can one odd permission, record or type make the whole render throw?
5. Do the tests prove what their names say? Which would still pass with the fix removed?
6. Every ASSUMPTION the change depends on: name the test that proves it, or say none exists.

## Finding format

Per finding: severity (BLOCKING: a leak, data loss, more open than the spec, injection, or a wrong claim the change rests on;
SHOULD-FIX; ACCEPTED-RISK), file and line, the concrete input that goes wrong, a fix, and VERIFIED or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
