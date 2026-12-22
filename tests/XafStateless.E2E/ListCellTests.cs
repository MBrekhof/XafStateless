using Microsoft.Playwright;

namespace XafStateless.E2E;

/// <summary>CARD-3653: a list cell of a multi-lookup member (Locked Members) shows its text in the grid's own style, not in a
/// browser text box (white in a dark theme). Read-only: any seeded database will do.</summary>
public class ListCellTests : DemoTest
{
    [Test] public async Task Locked_members_are_plain_text_in_the_states_list()
    {
        SetDefaultExpectTimeout(S.TimeoutMs);
        await LogIn(Page, S.Designer);
        await CloseAllTabs(Page);
        await Nav(Page, "Workflow", "Workflow Definition");
        await Page.GetByRole(AriaRole.Gridcell, new() { Name = "purchase-request", Exact = true }).First.ClickAsync();
        await Page.GetByRole(AriaRole.Tab, new() { Name = "States", Exact = true }).ClickAsync();
        var states = Page.GetByRole(AriaRole.Tabpanel, new() { Name = "States" });
        await Expect(states.GetByRole(AriaRole.Gridcell, new() { Name = "Amount", Exact = true }).First).ToHaveTextAsync("Amount");
        await Expect(states.Locator("td input[readonly]")).ToHaveCountAsync(0);
        await Shot(Page, "40-states-list-light");
        await SetTheme("dark");   // kept in this test's own browser context only
        await Shot(Page, "40-states-list-dark");
    }

    /// <summary>True when the element draws an image; a missing one leaves an empty placeholder element.</summary>
    static Task<bool> HasIcon(ILocator element) => element.EvaluateAsync<bool>(@"e => [e, ...e.querySelectorAll('*')].some(x => {
        const s = getComputedStyle(x);
        return x.tagName === 'svg' || (x.tagName === 'IMG' && x.naturalWidth > 0) || /url\(.*DXImage|url\(.*\.(svg|png)|url\(.{0,2}data:/i.test(s.maskImage + s.backgroundImage);
    })");

    async Task SetTheme(string mode)
    {
        await Button(Page, "Settings").ClickAsync();
        await Page.Locator($".themeswitcher-fluent-mode-{mode}").ClickAsync();
        await Until($"the theme is {mode}", async () => await Page.EvaluateAsync<bool>(
            "() => { const c = getComputedStyle(document.body).backgroundColor.match(/[0-9.]+/g).map(Number); return (c[0] + c[1] + c[2] < 384); }") == (mode == "dark"));
        await Page.WaitForTimeoutAsync(500);   // the colours fade
    }

    /// <summary>The demo's entry screen: its Start action names an icon that exists.</summary>
    [Test] public async Task Start_requests_has_its_icon()
    {
        SetDefaultExpectTimeout(S.TimeoutMs);
        await LogIn(Page, S.Approver);
        await CloseAllTabs(Page);
        var item = Page.GetByRole(AriaRole.Treeitem, new() { Name = "Start requests", Exact = true });
        if (!await item.IsVisibleAsync()) await Page.GetByRole(AriaRole.Application, new() { Name = "Default", Exact = true }).ClickAsync();
        await item.ClickAsync();
        await Expect(Button(Page, "Start")).ToBeVisibleAsync();
        await Until("the Start action has an icon", () => HasIcon(Button(Page, "Start")));
        await Shot(Page, "41-start-requests-icon");
    }
}
