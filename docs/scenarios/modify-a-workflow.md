# Scenario 2: modify a workflow

Finance must also approve. You add that step to the `quick-approval` workflow from
[scenario 1](create-a-workflow.md). Requests that are already running are not affected.

A published version cannot be edited. You make a new version, change that, and publish it.

## 1. Make a new version

1. Log in as `designer`, open **Workflow > Workflow Definition** and open `quick-approval`.
2. Click **New version**. Version 2 opens as a draft, with the same steps in the same places.
3. Open the **Design** tab.

A workflow has one draft at a time. To throw the draft away, use **Delete**; version 1 stays in use.

## 2. Add the Finance step

Click **Review**, then **Add step**: Key `finance`, Caption Finance, Kind Task, **Task Role** Approvers. Click **Close**.

The demo has no separate finance role, so Approvers decides this one too.

## 3. Send Approve to Finance

Click the word **Approve** on the arrow. A dot appears at the arrow's end: drag it from Approved to Finance.

![Approve now leads to Finance; Finance and Approved have a dashed red border](../screenshots/scenario-modify-problem.png)

Two steps turn red: Finance has no way out, and nothing leads to Approved any more. **Publish** is grey until both are
fixed.

## 4. Make room

Drag **Approved** one place to the right, then drag **Finance** to where Approved was. **Fit** brings everything into
view, and the **−** button zooms out if you need more space.

## 5. Connect Finance and publish

| From | To | Action name |
|---|---|---|
| Finance | Approved | `Approve` |
| Finance | Rejected | `Reject` |

![Version 2: Review leads to Finance, and Finance to Approved or Rejected](../screenshots/scenario-modify-drawn.png)

Click **Publish**. Version 2 is now in use and version 1 is retired.

There is no undo in the drawing. To go back to the last saved state, close the tab without saving.

## 6. See the difference

As `approver`:

1. Under **Workflow > Workflow Task**, open the review task of `Office chairs`, which started on version 1. After
   **Decide > Approve** the request goes straight to Approved.
2. Make a new request `Projector`, **Start workflow > quick-approval**, **Transition > Submit**, and approve its review
   task. A second task appears, for Finance. Approve that one too, and the request goes to Approved.
