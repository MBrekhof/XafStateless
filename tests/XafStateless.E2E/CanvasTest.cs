using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace XafStateless.E2E;

/// <summary>Base of the tests that use the designer's canvas (CARD-3656) on <c>Page</c>: one helper per gesture.</summary>
public abstract class CanvasTest : DemoTest
{
    protected ILocator Canvas => Page.Locator(".xafstateless-canvas:visible");
    protected ILocator Design => Page.GetByRole(AriaRole.Tab, new() { Name = "Design", Exact = true });   // XAF reopens the user's last tab
    protected ILocator Step(string caption) => Canvas.Locator(".node").Filter(new() { HasTextString = caption });
    protected ILocator Action(string label) => Canvas.GetByRole(AriaRole.Button, new() { NameRegex = new Regex($"^Action {label}:") });
    protected ILocator Tool(string name) => Page.GetByRole(AriaRole.Toolbar, new() { Name = "Designer" }).GetByRole(AriaRole.Button, new() { Name = name, Exact = true });

    protected async Task AddStep(string key, string caption, string? kind = null, Func<Task>? configure = null)
    {
        await Tool("Add step").ClickAsync();
        await Popup(Page).GetByRole(AriaRole.Textbox, new() { Name = "Key*" }).FillAsync(key);
        await Popup(Page).GetByRole(AriaRole.Textbox, new() { Name = "Caption*" }).FillAsync(caption);
        if (kind != null) await Pick(Page, "Kind", kind);
        if (kind == "Task") await Pick(Page, "Task Role", "Approvers");
        if (configure != null) await configure();
        await ClosePopup(Page);
        await Expect(Step(caption)).ToBeVisibleAsync();
    }

    protected async Task<(float X, float Y)> Centre(ILocator l)
    {
        await Canvas.ScrollIntoViewIfNeededAsync();   // the mouse does not scroll by itself
        LocatorBoundingBoxResult? b = null;
        await Until("the element has a place", async () => (b = await l.BoundingBoxAsync()) != null);   // null while a redraw replaces it
        return (b!.X + b.Width / 2, b.Y + b.Height / 2);
    }

    protected async Task Drag(ILocator from, (float X, float Y) to)
    {
        var (x, y) = await Centre(from);
        // Right after a popup closes, XAF's "Loading..." overlay still covers the page for a moment and would take the press.
        await Until("the canvas is uncovered", () => Page.EvaluateAsync<bool>(
            "({ x, y }) => !!document.elementFromPoint(x, y)?.closest('.xafstateless-canvas')", new { x = (double)x, y = (double)y }));
        await Page.Mouse.MoveAsync(x, y);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(to.X, to.Y, new() { Steps = 8 });
        await Page.Mouse.UpAsync();
    }

    protected async Task Connect(string from, string to) => await Drag(Step(from).Locator(".port"), await Centre(Step(to)));
}
