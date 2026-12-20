# Scenario 1: create a workflow

You build `quick-approval` for purchase requests: someone submits a request, an approver approves or rejects it, and an
approved request is marked as ordered. About ten minutes, no code.

You need the demo running ([How to run](../../README.md#how-to-run)). All passwords are empty.

## 1. Start the definition

1. Log in as `designer`.
2. Open **Workflow > Workflow Definition** and click **New**.
3. **Name**: `quick-approval`. **Target Type Name**: Purchase Request.
4. Open the **Design** tab.

## 2. Add the steps

**Add step** opens a popup for the new step. Fill it in and click **Close**. Nothing is stored until you save, publish or
run a dry run.

| Order | Key | Caption | Kind | Also |
|---|---|---|---|---|
| 1 | `draft` | Draft | Manual | the first step you add is the initial one |
| 2 | `review` | Review | Task | **Task Role**: Approvers; one effect, below |
| 3 | `approved` | Approved | Final | one effect, below |
| 4 | `rejected` | Rejected | Final | click **Review** before **Add step**, so the new step lands under Approved |

An effect is what a step does when a request enters it. Click **New** under **Effects** in the step's popup:

| Step | Kind | Target | Value |
|---|---|---|---|
| Review | Notify | Approvers | `Please review {Title}` |
| Approved | Set field | Ordered | `true` |

![The popup of the Review step: a Task for Approvers with one Notify effect](../screenshots/scenario-create-step.png)

Steps with a dashed red border are not finished yet. Here they only miss their connections.

## 3. Connect them

Drag from the dot on the right of a step to the next step. The new arrow is called "Next": double-click that word, fill in
**Action name** and close the popup. Do this three times:

| From | To | Action name |
|---|---|---|
| Draft | Review | `Submit` |
| Review | Approved | `Approve` |
| Review | Rejected | `Reject` |

The action names are what users see: Submit under **Transition** on the request, Approve and Reject under **Decide** on the
task.

![The finished drawing: Draft, Review, and from there Approved or Rejected](../screenshots/scenario-create-drawn.png)

## 4. Try it out and publish

1. Click **Dry run**, type `Submit; Approve` in **Path** and click **OK**. **Result** shows the steps it went through. This
   saves the draft, but starts nothing. Click **Cancel** to close the popup.
2. Click **Publish**. Version 1 is now in use and can no longer be edited.

![The dry run: Submit leads to review, Approve leads to approved](../screenshots/scenario-create-dry-run.png)

If **Publish** is grey, hover over it: the tooltip names the first problem.

## 5. Use it

1. In another browser (or a private window), log in as `approver`.
2. **Purchase Request > New**: Title `Office chairs`, Amount 50, **Save**.
3. **Start workflow > quick-approval**, then **Transition > Submit**. The request is now in Review.
4. The task waits under **Workflow > Workflow Task**. To see the workflow finish, open the task and choose **Decide >
   Approve**: the request goes to Approved and **Ordered** is checked.

Going on with scenario 2? Then skip step 4: it shows what happens to a request that is still in Review.

Next: [Scenario 2: modify a workflow](modify-a-workflow.md)
