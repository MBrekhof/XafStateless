# Scenario 3: send an email

You build `order-mail` for purchase requests: when a request is ordered, the person who asked for it and the supplier each
get a mail. About five minutes, no code. It stands on its own; you do not need scenarios 1 and 2.

You need the demo running ([How to run](../../README.md#how-to-run)). All passwords are empty. The demo has no mail server: it
writes each mail to the console window it runs in.

## 1. Start the workflow

1. Log in as `designer`, open **Workflow > Workflow Definition** and click **New**.
2. **Name**: `order-mail`. **Target Type Name**: Purchase Request.
3. Open the **Design** tab and click **Add step**: Key `draft`, Caption Draft, Kind Manual. Click **Close**.

## 2. Add the step that sends the mails

Click **Add step** again: Key `ordered`, Caption Ordered, Kind Final. Then click **New** under **Effects** in the same popup,
once for each mail:

| Kind | Target | Mail Subject | Value |
|---|---|---|---|
| Send email | `@requester` | `Your request {Title} is ordered` | `We ordered {Title} for {Amount}.` |
| Send email | `[SupplierEmail]` | `Order: {Title}` | `Please deliver {Title}.` |

**Value** is the text of the mail and can have several lines. A field name between braces is replaced by its value.

![The mail to the supplier: Kind, Target, Mail Subject and Value](../screenshots/scenario-mail-effect.png)

**Target** says who gets the mail:

| Target | Who gets it |
|---|---|
| `@requester` | the user who started the workflow |
| `@Buyer`, `@Approver` | the user in that field of the request |
| a role, such as `Approvers` | every active user with that role, one mail each |
| `[SupplierEmail]` | the address in that field of the request |
| Fixed address | the address you type under **Address** |

## 3. Connect and publish

Drag from the dot on Draft to Ordered, double-click the word "Next", and fill in `Order` as **Action name**. Close the popup and
click **Publish**.

**Not everything may leave the application.** A user only gets to read what they may see in the application. For an address outside
it, the application's developer decides which fields a mail may show; in the demo a supplier may see the title, not the amount.
To see that, add `{Amount}` to the supplier's text before you publish: the Ordered step turns red, **Publish** is grey, and its
tooltip says that 'Amount' is not released for mail to outside addresses.

## 4. Use it

1. In another browser (or a private window), log in as `approver`.
2. **Purchase Request > New**: Title `Desk lamps`, Amount 75, Supplier Email `sales@example.com`, **Save**.
3. **Start workflow > order-mail**, then **Transition > Order**. The request is now in Ordered. The workflow never waits for a
   mail.

## 5. See what was sent

As `designer`, open **Workflow > Background work** and click **Refresh** after a few seconds. There is one row for each mail:

![The Background work list: two mails for Desk lamps, both sent](../screenshots/scenario-mail-list.png)

| State | Meaning |
|---|---|
| Pending | not sent yet, or a try failed and the next one is planned: five in all, over about two and a half hours |
| Done | handed to the mail server |
| Failed | not sent; **Message** says why, for example that `[SupplierEmail]` is empty |
| Skipped | the user may not read the request, no longer has the role or is no longer active |

An administrator can select a failed mail and click **Try again**. That helps when the mail server was down. It does not help
when the address in the request was empty or wrong: a mail uses the values from the moment the request entered the step.

To add a mail to a workflow that is already published, make a new version first, as in
[scenario 2](modify-a-workflow.md).

For developers: how your own application sends mail, and which fields may leave it, is in
[Integrating, step 12](../integrating.md#send-email).
