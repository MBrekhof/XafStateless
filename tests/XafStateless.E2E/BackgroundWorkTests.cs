using Microsoft.Playwright;

namespace XafStateless.E2E;

/// <summary>Background work (CARD-3680) in the running demo: a workflow with a Background state drawn and published, two requests that
/// leave it by different outcomes of the demo's job, and the Background work list.</summary>
public class BackgroundWorkTests : CanvasTest
{
    [Test]
    public async Task A_workflow_waits_for_its_job_and_follows_the_outcome()
    {
        SetDefaultExpectTimeout(S.TimeoutMs);
        var name = $"import-{Guid.NewGuid():N}"[..16];
        await LogIn(Page, S.Designer);
        await CloseAllTabs(Page);
        await Nav(Page, "Workflow", "Workflow Definition");
        await Button(Page, "New").ClickAsync();
        await Page.GetByRole(AriaRole.Textbox, new() { Name = "Name*" }).FillAsync(name);
        await Pick(Page, "Target Type Name*", "Purchase Request");
        await Design.ClickAsync();
        try
        {
            await AddStep("start", "Start");
            await AddStep("importing", "Importing", "Background", async () =>
            {
                await Popup(Page).GetByRole(AriaRole.Button, new() { Name = "New", Exact = true }).ClickAsync();
                await Expect(Page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(2);
                await Pick(Page, "Kind", "Start job");
                await Pick(Page, "Target*", "import-prices");
                await Popup(Page).GetByRole(AriaRole.Textbox, new() { Name = "Value", Exact = true }).FillAsync("prices for {Title}");
                await Shot(Page, "50-start-job");
                await ClosePopup(Page, 1);
            });
            await AddStep("imported", "Imported", "Final");
            await AddStep("correct", "Correct file", "Final");
            await Tool("Fit").ClickAsync();
            await Connect("Start", "Importing");
            await Connect("Importing", "Imported");
            await Connect("Importing", "Correct file");
            await Expect(Action("Done")).ToHaveCountAsync(1);       // named after the job's outcomes
            await Expect(Action("Rejected")).ToHaveCountAsync(1);
            await Expect(Button(Page, "Publish")).ToBeDisabledAsync();   // Failed has no exit yet
            await Connect("Importing", "Correct file");
            await Expect(Action("Failed")).ToHaveCountAsync(1);
            await Shot(Page, "51-background-drawn");
            await Page.EvaluateAsync("() => document.body.classList.add('dxbl-theme-dark')");   // the canvas follows it; XAF's own pages do not
            await Canvas.ScreenshotAsync(new() { Path = ShotPath("52b-background-dark"), Animations = ScreenshotAnimations.Disabled });
            await Page.EvaluateAsync("() => document.body.classList.remove('dxbl-theme-dark')");

            // An exit's form shows no condition and no role.
            await Action("Failed").FocusAsync();
            await Tool("Open").ClickAsync();
            await Expect(Popup(Page).GetByRole(AriaRole.Textbox, new() { Name = "Action name*" })).ToHaveValueAsync("Failed");
            await Expect(Popup(Page).GetByRole(AriaRole.Combobox, new() { Name = "Required Role", Exact = true })).ToHaveCountAsync(0);
            await Expect(Popup(Page).GetByText("Criteria", new() { Exact = true })).ToHaveCountAsync(0);
            await Shot(Page, "52-background-exit");
            await ClosePopup(Page);

            await Button(Page, "Publish").ClickAsync();
            await Expect(Alert(Page, $"'{name}' v1 published.")).ToBeVisibleAsync();

            var approver = await LogIn(await (await Browser.NewContextAsync(ContextOptions())).NewPageAsync(), S.Approver);
            await CloseAllTabs(approver);
            foreach (var (title, amount, end) in new[] { ($"Desk {name}", 50m, "Imported"), ($"Empty {name}", 0m, "Correct file") })
            {
                await NewRequest(approver, title, amount);
                await Choose(approver, "Start workflow", name);
                await Choose(approver, "Transition", "Next");
                await Expect(Button(approver, "Transition")).ToBeHiddenAsync();
                await Until($"{title} is {end}", async () => { await Refresh(approver); return await WorkflowLink(approver, end).IsVisibleAsync(); });
            }
            await Expect(approver.GetByRole(AriaRole.Treeitem, new() { Name = "Background work", Exact = true })).ToHaveCountAsync(0);   // not for participants

            await Nav(Page, "Workflow", "Background work");
            await Expect(Row(Page, $"Desk {name}", "Prices imported")).ToBeVisibleAsync();
            await Expect(Row(Page, $"Empty {name}", "The request has no amount")).ToBeVisibleAsync();
            await Expect(Button(Page, "New")).ToHaveCountAsync(0);
            await Expect(Button(Page, "Try again")).ToHaveCountAsync(0);   // a designer reads the list only
            await Shot(Page, "53-background-work");
        }
        catch { await Shot(Page, "zz-background-failed"); throw; }
    }

    [Test]
    public async Task An_administrator_tries_failed_work_again()
    {
        SetDefaultExpectTimeout(S.TimeoutMs);
        var name = $"order-{Guid.NewGuid():N}"[..16];
        await LogIn(Page, "Admin");
        await CloseAllTabs(Page);
        await Nav(Page, "Workflow", "Workflow Definition");
        await Button(Page, "New").ClickAsync();
        await Page.GetByRole(AriaRole.Textbox, new() { Name = "Name*" }).FillAsync(name);
        await Pick(Page, "Target Type Name*", "Purchase Request");
        await Design.ClickAsync();
        try
        {
            await AddStep("ordered", "Ordered", "Manual", async () =>   // does not wait for the job
            {
                await Popup(Page).GetByRole(AriaRole.Button, new() { Name = "New", Exact = true }).ClickAsync();
                await Expect(Page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(2);
                await Pick(Page, "Kind", "Start job");
                await Pick(Page, "Target*", "import-prices");
                await ClosePopup(Page, 1);
            });
            await AddStep("end", "End", "Final");
            await Tool("Fit").ClickAsync();
            await Connect("Ordered", "End");
            await Button(Page, "Publish").ClickAsync();   // connecting was the last edit
            await Expect(Alert(Page, $"'{name}' v1 published.")).ToBeVisibleAsync();

            await NewRequest(Page, $"Minus {name}", -1);
            await Choose(Page, "Start workflow", name);
            await Expect(Button(Page, "Transition")).ToBeVisibleAsync();

            await Nav(Page, "Workflow", "Background work");
            var row = Row(Page, $"Minus {name}", "The amount is negative");
            await Until("the job failed", async () => { await Refresh(Page); return await row.IsVisibleAsync(); });
            await row.GetByRole(AriaRole.Checkbox).First.CheckAsync();
            await Expect(Button(Page, "Try again")).ToBeEnabledAsync();
            await Shot(Page, "55-try-again");
            await Button(Page, "Try again").ClickAsync();
            await Expect(row).ToBeHiddenAsync();   // Pending again, without the message
            await Until("the job failed again", async () => { await Refresh(Page); return await row.IsVisibleAsync(); });
        }
        catch { await Shot(Page, "zz-try-again-failed"); throw; }
    }

    /// <summary>The recipients are signed in by the demo's background loop, without a request: the designers may not read the request, which
    /// only their own permissions tell.</summary>
    [Test]
    public async Task A_workflow_sends_mail_to_those_who_may_read_the_record()
    {
        SetDefaultExpectTimeout(S.TimeoutMs);
        var name = $"mail-{Guid.NewGuid():N}"[..14];
        await LogIn(Page, "Admin");
        await CloseAllTabs(Page);
        await Nav(Page, "Workflow", "Workflow Definition");
        await Button(Page, "New").ClickAsync();
        await Page.GetByRole(AriaRole.Textbox, new() { Name = "Name*" }).FillAsync(name);
        await Pick(Page, "Target Type Name*", "Purchase Request");
        await Design.ClickAsync();
        ILocator Field(string label) => Popup(Page).GetByRole(AriaRole.Textbox, new() { Name = label, Exact = true });
        async Task Mail(string target, string? address = null)
        {
            await Popup(Page).GetByRole(AriaRole.Button, new() { Name = "New", Exact = true }).ClickAsync();
            await Expect(Page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(2);
            await Expect(Field("Mail Subject")).ToHaveCountAsync(0);
            await Pick(Page, "Kind", "Send email");
            await Pick(Page, "Target*", target);
            await Field("Mail Subject").FillAsync("Order {Title}");
            await Field("Value").FillAsync("We order {Title}.");
            if (address == null) await Expect(Field("Address")).ToHaveCountAsync(0);
            else
            {
                await Field("Address").FillAsync(address);
                await Shot(Page, "56-send-email");
            }
            await ClosePopup(Page, 1);
        }
        try
        {
            await AddStep("ordered", "Ordered", "Manual", async () =>
            {
                await Mail("Approvers");
                await Mail("WorkflowDesigners");
                await Mail("[SupplierEmail]");
                await Mail("Fixed address", "orders@example.com");
                await Shot(Page, "57-mail-effects");
            });
            await AddStep("end", "End", "Final");
            await Tool("Fit").ClickAsync();
            await Connect("Ordered", "End");
            await Button(Page, "Publish").ClickAsync();
            await Expect(Alert(Page, $"'{name}' v1 published.")).ToBeVisibleAsync();

            await NewRequest(Page, $"Desk {name}", 50);
            await Choose(Page, "Start workflow", name);
            await Expect(Button(Page, "Transition")).ToBeVisibleAsync();

            await Nav(Page, "Workflow", "Background work");
            ILocator Mailed(string recipient, string state) => Row(Page, $"Desk {name}", recipient).Filter(new() { HasText = state });
            await Until("the mails were handled", async () => { await Refresh(Page); return await Row(Page, $"Desk {name}", "Pending").CountAsync() == 0; });
            await Expect(Mailed("approver", "Done")).ToHaveCountAsync(1);
            await Expect(Mailed("designer", "the user may not read the record")).ToHaveCountAsync(1);
            await Expect(Mailed("[SupplierEmail]", "[SupplierEmail] is empty")).ToHaveCountAsync(1);
            await Expect(Mailed("orders@example.com", "Done")).ToHaveCountAsync(1);
            await Shot(Page, "58-mail-list");
        }
        catch { await Shot(Page, "zz-mail-failed"); throw; }
    }
}
