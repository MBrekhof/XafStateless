using Microsoft.Playwright;

namespace XafStateless.E2E;

/// <summary>CARD-3681: the workflow buttons on screen for a user who reads every request and may change those below 1000 only
/// (the demo's user small). That criteria through an unreadable reference are judged rightly is tested in the Module tests:
/// the demo makes referenced users readable. Needs the seeded purchase-request workflow; leaves four requests.</summary>
public class WriteCriteriaTests : DemoTest
{
    [Test] public async Task Buttons_follow_the_write_criteria()
    {
        SetDefaultExpectTimeout(S.TimeoutMs);
        var run = Guid.NewGuid().ToString("N")[..6];
        string Title(string what) => $"{what} {run}";

        var approver = await LogIn(await (await Browser.NewContextAsync(ContextOptions())).NewPageAsync(), S.Approver);
        await CloseAllTabs(approver);
        foreach (var (what, amount, start) in new[] { ("Small", 500m, false), ("Large", 5000m, false), ("Small started", 500m, true), ("Large started", 5000m, true) })
        {
            await NewRequest(approver, Title(what), amount);
            if (!start) continue;
            await Choose(approver, "Start workflow", "purchase-request");
            await Expect(Button(approver, "Transition")).ToBeVisibleAsync();
        }

        var user = await LogIn(Page, "small");
        await CloseAllTabs(user);
        // The allowed one first, so that a hidden button is never a page that is still loading.
        await OpenRequest(user, Title("Small"));
        await Expect(Button(user, "Start workflow")).ToBeVisibleAsync();
        await OpenRequest(user, Title("Large"));
        await Expect(user.GetByRole(AriaRole.Textbox, new() { Name = "Title" })).ToHaveValueAsync(Title("Large"));
        await Expect(Button(user, "Start workflow")).ToBeHiddenAsync();
        await Expect(Button(user, "Transition")).ToBeHiddenAsync();
        await Shot(user, "42-write-criteria-exclude-start");
        await OpenRequest(user, Title("Small started"));
        await Expect(Button(user, "Transition")).ToBeVisibleAsync();
        await OpenRequest(user, Title("Large started"));
        await Expect(user.GetByRole(AriaRole.Textbox, new() { Name = "Title" })).ToHaveValueAsync(Title("Large started"));
        await Expect(Button(user, "Transition")).ToBeHiddenAsync();
        await Shot(user, "43-write-criteria-exclude-transition");

        await OpenRequest(user, Title("Small"));   // and the allowed one works
        await Choose(user, "Start workflow", "purchase-request");
        await Expect(Button(user, "Transition")).ToBeVisibleAsync();
    }
}
