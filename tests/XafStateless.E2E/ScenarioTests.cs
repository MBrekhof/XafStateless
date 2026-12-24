using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace XafStateless.E2E;

/// <summary>Follows docs/scenarios step by step and takes their pictures (scenario-*.png, copied to docs/screenshots by hand):
/// change the pages and this test together. Needs a freshly seeded database: it looks rows up by title.</summary>
public class ScenarioTests : CanvasTest
{
    const string Name = "quick-approval", First = "Office chairs", Second = "Projector";

    /// <summary>An effect in the open step popup.</summary>
    async Task AddEffect(string kind, string target, string value, string? mailSubject = null)
    {
        await Popup(Page).GetByRole(AriaRole.Button, new() { Name = "New", Exact = true }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(2);
        if (kind != "Notify") await Pick(Page, "Kind", kind);   // Notify is the default
        await Pick(Page, "Target*", target);
        if (mailSubject != null) await Popup(Page).GetByRole(AriaRole.Textbox, new() { Name = "Mail Subject", Exact = true }).FillAsync(mailSubject);
        await Popup(Page).GetByRole(AriaRole.Textbox, new() { Name = "Value", Exact = true }).FillAsync(value);
        await ClosePopup(Page, 1);
    }

    /// <summary>Draws an action and names it.</summary>
    async Task ConnectAs(string from, string to, string action)
    {
        await Connect(from, to);
        await Action("Next").Locator("text").DblClickAsync();
        await Popup(Page).GetByRole(AriaRole.Textbox, new() { Name = "Action name*" }).FillAsync(action);
        await ClosePopup(Page);
        await Expect(Canvas.GetByRole(AriaRole.Button, new() { Name = $"Action {action}: {from} to {to}" })).ToHaveCountAsync(1);
    }

    async Task DrawingShot(string name) =>
        await Canvas.ScreenshotAsync(new() { Path = ShotPath(name), Animations = ScreenshotAnimations.Disabled });

    async Task StartAndSubmit(IPage approver, string title)
    {
        await NewRequest(approver, title, 50);
        await Choose(approver, "Start workflow", Name);
        await Choose(approver, "Transition", "Submit");
        await Expect(WorkflowLink(approver, "Review")).ToBeVisibleAsync();
    }

    [Test]
    public async Task Create_a_workflow_then_modify_it()
    {
        SetDefaultExpectTimeout(S.TimeoutMs);
        var approver = await LogIn(await (await Browser.NewContextAsync(ContextOptions())).NewPageAsync(), S.Approver);
        await CloseAllTabs(approver);
        await LogIn(Page, S.Designer);
        await CloseAllTabs(Page);
        try
        {
            await Create(approver);
            await Modify(approver);
        }
        catch { await Shot(Page, "zz-scenario-designer"); await Shot(approver, "zz-scenario-approver"); throw; }
    }

    /// <summary>docs/scenarios/send-an-email.md; stands on its own.</summary>
    [Test]
    public async Task Send_an_email()
    {
        const string name = "order-mail", title = "Desk lamps", supplierText = "Please deliver {Title}.";
        SetDefaultExpectTimeout(S.TimeoutMs);
        var approver = await LogIn(await (await Browser.NewContextAsync(ContextOptions())).NewPageAsync(), S.Approver);
        await CloseAllTabs(approver);
        await LogIn(Page, S.Designer);
        await CloseAllTabs(Page);
        try
        {
            // 1. The definition and its two steps.
            await Nav(Page, "Workflow", "Workflow Definition");
            await Button(Page, "New").ClickAsync();
            await Page.GetByRole(AriaRole.Textbox, new() { Name = "Name*" }).FillAsync(name);
            await Pick(Page, "Target Type Name*", "Purchase Request");
            await Design.ClickAsync();
            await AddStep("draft", "Draft");

            // 2. The mails.
            await AddStep("ordered", "Ordered", "Final", async () =>
            {
                await AddEffect("Send email", "@requester", "We ordered {Title} for {Amount}.", "Your request {Title} is ordered");
                await AddEffect("Send email", "[SupplierEmail]", supplierText, "Order: {Title}");
                await Popup(Page).GetByRole(AriaRole.Gridcell, new() { Name = "[SupplierEmail]", Exact = true }).ClickAsync();
                await Expect(Page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(2);
                await Shot(Page, "scenario-mail-effect");
                await ClosePopup(Page, 1);
            });
            await Tool("Fit").ClickAsync();
            await ConnectAs("Draft", "Ordered", "Order");

            // 3. An amount in the supplier's mail is refused.
            async Task SupplierText(string text)
            {
                await Step("Ordered").DblClickAsync();
                await Popup(Page).GetByRole(AriaRole.Gridcell, new() { Name = "[SupplierEmail]", Exact = true }).ClickAsync();
                await Expect(Page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(2);
                await Popup(Page).GetByRole(AriaRole.Textbox, new() { Name = "Value", Exact = true }).FillAsync(text);
                await ClosePopup(Page, 1);
                await ClosePopup(Page);
            }
            await Expect(Canvas.Locator(".node.problem")).ToHaveCountAsync(0);
            await SupplierText(supplierText + " Price: {Amount}");
            await Expect(Step("Ordered")).ToHaveClassAsync(new Regex("problem"));
            await Expect(Button(Page, "Publish")).ToBeDisabledAsync();
            await Expect(Button(Page, "Publish")).ToHaveAttributeAsync("title", new Regex("'Amount' is not released for mail to outside addresses"));
            await SupplierText(supplierText);
            await Expect(Canvas.Locator(".node.problem")).ToHaveCountAsync(0);
            await Button(Page, "Publish").ClickAsync();
            await Expect(Alert(Page, $"'{name}' v1 published.")).ToBeVisibleAsync();

            // 4. A request, and its two mails in the list.
            await NewRequest(approver, title, 75, "sales@example.com");
            await Choose(approver, "Start workflow", name);
            await Choose(approver, "Transition", "Order");
            await Expect(WorkflowLink(approver, "Ordered")).ToBeVisibleAsync();
            await Nav(Page, "Workflow", "Background work");
            foreach (var recipient in new[] { "approver", "[SupplierEmail]" })
                await Until($"the mail to {recipient} is sent", async () =>
                {
                    await Refresh(Page);
                    return await Row(Page, title, recipient).Filter(new() { HasText = "Sent" }).CountAsync() == 1;
                });
            await Shot(Page, "scenario-mail-list");
        }
        catch { await Shot(Page, "zz-scenario-mail-designer"); await Shot(approver, "zz-scenario-mail-approver"); throw; }
    }

    /// <summary>docs/scenarios/create-a-workflow.md</summary>
    async Task Create(IPage approver)
    {
        // 1. The definition.
        await Nav(Page, "Workflow", "Workflow Definition");
        await Button(Page, "New").ClickAsync();
        await Page.GetByRole(AriaRole.Textbox, new() { Name = "Name*" }).FillAsync(Name);
        await Pick(Page, "Target Type Name*", "Purchase Request");
        await Design.ClickAsync();

        // 2. The steps.
        await AddStep("draft", "Draft");
        await AddStep("review", "Review", "Task", async () =>
        {
            await AddEffect("Notify", "Approvers", "Please review {Title}");
            await Shot(Page, "scenario-create-step");
        });
        await AddStep("approved", "Approved", "Final", () => AddEffect("Set field", "Ordered", "true"));
        await Step("Review").ClickAsync();
        await AddStep("rejected", "Rejected", "Final");
        await Tool("Fit").ClickAsync();

        // 3. The actions.
        await ConnectAs("Draft", "Review", "Submit");
        await ConnectAs("Review", "Approved", "Approve");
        await ConnectAs("Review", "Rejected", "Reject");
        await DrawingShot("scenario-create-drawn");

        // 4. Dry run, publish.
        await Expect(Canvas.Locator(".node.problem")).ToHaveCountAsync(0);
        await Button(Page, "Dry run").ClickAsync();
        await Popup(Page).GetByRole(AriaRole.Textbox, new() { Name = "Path" }).FillAsync("Submit; Approve");
        await Popup(Page).GetByRole(AriaRole.Button, new() { Name = "OK", Exact = true }).ClickAsync();
        await Expect(Popup(Page).GetByLabel("Result")).ToHaveValueAsync(new Regex("draft --Submit--> review\\s+review --Approve--> approved"));
        await Shot(Page, "scenario-create-dry-run");
        await Popup(Page).GetByRole(AriaRole.Button, new() { Name = "Cancel", Exact = true }).ClickAsync();
        await Button(Page, "Publish").ClickAsync();
        await Expect(Alert(Page, $"'{Name}' v1 published.")).ToBeVisibleAsync();

        // 5. Run it: this request stays in Review for the second scenario.
        await StartAndSubmit(approver, First);
    }

    /// <summary>docs/scenarios/modify-a-workflow.md</summary>
    async Task Modify(IPage approver)
    {
        // 1. A new version.
        await Nav(Page, "Workflow", "Workflow Definition");
        await Row(Page, Name, "Published").GetByRole(AriaRole.Gridcell, new() { Name = Name, Exact = true }).ClickAsync();
        await Button(Page, "New version").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Spinbutton, new() { Name = "Version" })).ToHaveValueAsync("2");
        await Design.ClickAsync();
        await Expect(Tool("Add step")).ToBeVisibleAsync();

        // 2. The new step.
        await Step("Review").ClickAsync();
        await AddStep("finance", "Finance", "Task");

        // 3. Approve goes to Finance, which has no way out yet: marked, and Publish is off.
        await Action("Approve").Locator("text").ClickAsync();
        await Drag(Canvas.Locator("[data-end]"), await Centre(Step("Finance")));
        await Expect(Action("Approve")).ToHaveAttributeAsync("aria-label", "Action Approve: Review to Finance");
        await Expect(Step("Finance")).ToHaveClassAsync(new Regex("problem"));
        await Expect(Button(Page, "Publish")).ToBeDisabledAsync();
        await DrawingShot("scenario-modify-problem");

        // 4. Tidy up: Approved makes room, Finance takes its place. (Before that, its arrows would run behind Rejected.)
        await Tool("Zoom out").ClickAsync();
        var (gapX, gapY) = await Centre(Step("Approved"));
        var column = gapX - (await Centre(Step("Review"))).X;
        await Drag(Step("Approved"), (gapX + column, gapY));
        await Until("Approved has made room", async () => (await Centre(Step("Approved"))).X > gapX + column * 0.6);
        await Drag(Step("Finance"), (gapX, gapY));
        await Until("Finance is in the gap", async () => Math.Abs((await Centre(Step("Finance"))).Y - gapY) < 30);
        await Tool("Fit").ClickAsync();

        // 5. Its two outcomes.
        await ConnectAs("Finance", "Approved", "Approve");
        await ConnectAs("Finance", "Rejected", "Reject");
        await Expect(Canvas.Locator(".node.problem")).ToHaveCountAsync(0);
        await DrawingShot("scenario-modify-drawn");
        await Button(Page, "Publish").ClickAsync();
        await Expect(Alert(Page, $"'{Name}' v2 published.")).ToBeVisibleAsync();

        // 6. The running request finishes on v1; a new one passes Finance.
        await OpenTask(approver, First, "review");
        await Decide(approver, "Approve");
        await OpenRequest(approver, First);
        await Expect(WorkflowLink(approver, "Approved")).ToBeVisibleAsync();
        await StartAndSubmit(approver, Second);
        await OpenTask(approver, Second, "review");
        await Decide(approver, "Approve");
        await OpenTask(approver, Second, "finance");
        await Decide(approver, "Approve");
        await OpenRequest(approver, Second);
        await Expect(WorkflowLink(approver, "Approved")).ToBeVisibleAsync();
        await Expect(approver.GetByRole(AriaRole.Checkbox, new() { Name = "Ordered", Exact = true })).ToBeCheckedAsync();
    }
}
