using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace XafStateless.E2E;

/// <summary>The graphical designer (CARD-3656) in the running demo: a workflow drawn, configured, saved and published on one
/// screen, with no tab opened and no Refresh.</summary>
public class CanvasTests : DemoTest
{
    ILocator Canvas => Page.Locator(".xafstateless-canvas:visible");
    ILocator Design => Page.GetByRole(AriaRole.Tab, new() { Name = "Design", Exact = true });   // XAF reopens the user's last tab
    ILocator Step(string caption) => Canvas.Locator(".node").Filter(new() { HasTextString = caption });
    ILocator Action(string label) => Canvas.GetByRole(AriaRole.Button, new() { NameRegex = new Regex($"^Action {label}:") });
    ILocator Tool(string name) => Page.GetByRole(AriaRole.Toolbar, new() { Name = "Designer" }).GetByRole(AriaRole.Button, new() { Name = name, Exact = true });

    async Task AddStep(string key, string caption, string? kind = null)
    {
        await Tool("Add step").ClickAsync();
        await Popup(Page).GetByRole(AriaRole.Textbox, new() { Name = "Key*" }).FillAsync(key);
        await Popup(Page).GetByRole(AriaRole.Textbox, new() { Name = "Caption*" }).FillAsync(caption);
        if (kind != null) await Pick(Page, "Kind", kind);
        if (kind == "Task") await Pick(Page, "Task Role", "Approvers");
        await ClosePopup(Page);
        await Expect(Step(caption)).ToBeVisibleAsync();
    }

    async Task<(float X, float Y)> Centre(ILocator l)
    {
        LocatorBoundingBoxResult? b = null;
        await Until("the element has a place", async () => (b = await l.BoundingBoxAsync()) != null);   // null while a redraw replaces it
        return (b!.X + b.Width / 2, b.Y + b.Height / 2);
    }

    async Task Drag(ILocator from, (float X, float Y) to)
    {
        var (x, y) = await Centre(from);
        await Page.Mouse.MoveAsync(x, y);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(to.X, to.Y, new() { Steps = 8 });
        await Page.Mouse.UpAsync();
    }

    async Task Connect(string from, string to) => await Drag(Step(from).Locator(".port"), await Centre(Step(to)));

    [Test]
    public async Task A_workflow_is_drawn_configured_and_published_on_one_screen()
    {
        SetDefaultExpectTimeout(S.TimeoutMs);
        await LogIn(Page, S.Designer);
        await CloseAllTabs(Page);
        await Nav(Page, "Workflow", "Workflow Definition");
        await Button(Page, "New").ClickAsync();
        var name = $"draw-{Guid.NewGuid():N}"[..16];
        await Page.GetByRole(AriaRole.Textbox, new() { Name = "Name*" }).FillAsync(name);
        await Pick(Page, "Target Type Name*", "Purchase Request");
        await Design.ClickAsync();
        var tabs = Page.GetByRole(AriaRole.Main).GetByRole(AriaRole.Button, new() { NameRegex = new Regex("close", RegexOptions.IgnoreCase) });
        var openTabs = await tabs.CountAsync();

        try
        {
            await AddStep("draft", "Draft");
            await Expect(Canvas.GetByRole(AriaRole.Button, new() { Name = "Step Draft, Manual, initial step" })).ToBeVisibleAsync();
            await AddStep("review", "Review", "Task");
            await AddStep("done", "Done", "Final");
            await Tool("Fit").ClickAsync();
            await Expect(Button(Page, "Publish")).ToBeDisabledAsync();   // nothing connected yet
            await Expect(Canvas.Locator(".node.problem")).Not.ToHaveCountAsync(0);

            await Connect("Draft", "Review");
            await Expect(Action("Next")).ToHaveCountAsync(1);
            await Connect("Review", "Done");
            await Connect("Review", "Draft");
            await Expect(Action("Next 2")).ToHaveAttributeAsync("aria-label", "Action Next 2: Review to Draft");
            await Connect("Review", "Review");
            await Expect(Action("Next 3")).ToHaveAttributeAsync("aria-label", "Action Next 3: Review to Review");

            // Configure an action from the canvas.
            await Canvas.GetByRole(AriaRole.Button, new() { Name = "Action Next: Draft to Review" }).Locator("text").DblClickAsync();
            await Popup(Page).GetByRole(AriaRole.Textbox, new() { Name = "Action name*" }).FillAsync("Submit");
            await ClosePopup(Page);
            await Expect(Action("Submit")).ToHaveCountAsync(1);
            await Shot(Page, "30-canvas-drawn");

            // The lists show the same, unsaved.
            await Page.GetByRole(AriaRole.Tab, new() { Name = "States", Exact = true }).ClickAsync();
            await Expect(Row(Page, "Review", "Approvers")).ToBeVisibleAsync();
            await Page.GetByRole(AriaRole.Tab, new() { Name = "Transitions", Exact = true }).ClickAsync();
            await Expect(Row(Page, "draft", "Submit")).ToBeVisibleAsync();
            await Design.ClickAsync();

            // Move the end of an action to another step, and remove it with the keyboard.
            await Action("Next 3").Locator("text").ClickAsync();
            await Drag(Canvas.Locator("[data-end]"), await Centre(Step("Done")));
            await Expect(Action("Next 3")).ToHaveAttributeAsync("aria-label", "Action Next 3: Review to Done");
            await Action("Next 3").FocusAsync();
            await Page.Keyboard.PressAsync("Delete");
            await Expect(Action("Next 3")).ToHaveCountAsync(0);

            // Moving one step leaves the others where they are.
            var before = (Draft: await Centre(Step("Draft")), Done: await Centre(Step("Done")));
            await Drag(Step("Done").Locator(".caption"), (before.Done.X, before.Done.Y + 90));
            await Until("Done moved", async () => Math.Abs((await Centre(Step("Done"))).Y - before.Done.Y - 90) < 15);
            Assert.That((await Centre(Step("Draft"))).X, Is.EqualTo(before.Draft.X).Within(1));
            await Step("Done").FocusAsync();
            await Page.Keyboard.PressAsync("ArrowDown");
            var place = await Step("Done").EvaluateAsync<string>("e => e.style.left + ' ' + e.style.top");

            // Renaming a key in the popup keeps the arrows.
            await Step("Review").DblClickAsync();
            await Popup(Page).GetByRole(AriaRole.Textbox, new() { Name = "Key*" }).FillAsync("check");
            await ClosePopup(Page);
            await Expect(Action("Submit")).ToHaveAttributeAsync("aria-label", "Action Submit: Draft to Review");

            await Expect(Button(Page, "Publish")).ToBeEnabledAsync();
            Assert.That(await tabs.CountAsync(), Is.EqualTo(openTabs), "no tab was opened on the way");
            await Button(Page, "Publish").ClickAsync();
            await Expect(Alert(Page, $"'{name}' v1 published.")).ToBeVisibleAsync();

            // Published: it draws as stored, opens read-only and cannot be edited.
            await Expect(Tool("Add step")).ToHaveCountAsync(0);
            await Expect(Canvas.Locator(".port")).ToHaveCountAsync(0);
            await Refresh(Page);
            await Expect(Step("Done")).ToBeVisibleAsync();
            Assert.That(await Step("Done").EvaluateAsync<string>("e => e.style.left + ' ' + e.style.top"), Is.EqualTo(place));
            await Step("Review").DblClickAsync();
            await Expect(Popup(Page).GetByRole(AriaRole.Textbox, new() { Name = "Key*" })).ToHaveValueAsync("check");
            await Expect(Popup(Page).GetByRole(AriaRole.Textbox, new() { Name = "Key*" })).Not.ToBeEditableAsync();
            await Shot(Page, "31-published-popup");
            await ClosePopup(Page);
            await Page.EvaluateAsync("() => document.body.classList.add('dxbl-theme-dark')");
            await Canvas.ScreenshotAsync(new() { Path = ShotPath("32-canvas-dark"), Animations = ScreenshotAnimations.Disabled });
        }
        catch { await Shot(Page, "zz-canvas-failed"); throw; }
    }

    [TestCase("throw new Error('load')", TestName = "The_view_survives_a_script_that_does_not_load")]
    [TestCase("export const create = () => ({ render() { throw new Error('render'); }, freeSpot() { throw new Error('spot'); }, dispose() { } })", TestName = "The_view_survives_an_error_in_the_script")]
    public async Task The_view_survives_a_broken_script(string script)
    {
        SetDefaultExpectTimeout(S.TimeoutMs);
        await Page.RouteAsync("**/canvas.js*", r => r.FulfillAsync(new() { ContentType = "text/javascript", Body = script }));
        await LogIn(Page, S.Designer);
        await CloseAllTabs(Page);
        await Nav(Page, "Workflow", "Workflow Definition");
        await Button(Page, "New").ClickAsync();
        await Design.ClickAsync();
        await Expect(Page.Locator(".xafstateless-canvas-missing")).ToBeVisibleAsync();
        await Tool("Add step").ClickAsync();
        await NewPart(Page, "States");   // the circuit is alive
        await ClosePopup(Page);
    }

    [Test]
    public async Task An_existing_workflow_is_laid_out_and_survives_a_tab_switch()
    {
        SetDefaultExpectTimeout(S.TimeoutMs);
        await LogIn(Page, S.Designer);
        await CloseAllTabs(Page);
        await Nav(Page, "Workflow", "Workflow Definition");
        await Row(Page, "purchase-request", "1").GetByRole(AriaRole.Gridcell, new() { Name = "purchase-request", Exact = true }).First.ClickAsync();
        await Design.ClickAsync();
        await Expect(Canvas.Locator(".node").First).ToBeVisibleAsync();
        await Expect(Tool("Add step")).ToHaveCountAsync(0);   // Published: read-only
        var count = await Canvas.Locator(".node").CountAsync();
        await Canvas.ScreenshotAsync(new() { Path = ShotPath("33-canvas-seeded"), Animations = ScreenshotAnimations.Disabled });
        await Page.GetByRole(AriaRole.Tab, new() { Name = "States", Exact = true }).ClickAsync();
        await Expect(Canvas).ToHaveCountAsync(0);
        await Design.ClickAsync();
        await Expect(Canvas.Locator(".node")).ToHaveCountAsync(count);
    }
}
