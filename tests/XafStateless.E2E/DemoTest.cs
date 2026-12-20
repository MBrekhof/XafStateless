using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Playwright;
using Microsoft.Playwright.NUnit;

namespace XafStateless.E2E;

public sealed class E2ESettings
{
    public string BaseUrl { get; set; } = "http://localhost:5000";
    public string Designer { get; set; } = "designer";
    public string Approver { get; set; } = "approver";
    public string Password { get; set; } = "";
    public float TimeoutMs { get; set; } = 20000;
    public string ScreenshotDir { get; set; } = "screenshots";

    public static readonly E2ESettings Instance = Load();

    static E2ESettings Load()
    {
        var s = new E2ESettings();
        new ConfigurationBuilder().SetBasePath(AppContext.BaseDirectory).AddJsonFile("appsettings.e2e.json").Build().Bind(s);
        return s;
    }
}

/// <summary>Base of the tests against the running demo: login, and one helper per UI gesture.</summary>
public abstract class DemoTest : PageTest
{
    protected static E2ESettings S => E2ESettings.Instance;

    public override BrowserNewContextOptions ContextOptions() => new() { ViewportSize = new() { Width = 1440, Height = 900 } };

    /// <summary>Retries <paramref name="condition"/> until it holds or the expect timeout passes (the diagram redraws in JS).</summary>
    internal static async Task Until(string what, Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(S.TimeoutMs);
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline) Assert.Fail($"timed out waiting until {what}");
            await Task.Delay(200);
        }
    }

    protected async Task<IPage> LogIn(IPage page, string user)
    {
        page.SetDefaultTimeout(S.TimeoutMs);
        await page.GotoAsync(S.BaseUrl, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.GetByLabel("User Name").FillAsync(user);
        if (S.Password.Length > 0) await page.GetByLabel("Password").FillAsync(S.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Log In" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = user, Exact = true }).WaitForAsync();   // the user menu: logged in, circuit up
        return page;
    }

    protected ILocator Button(IPage p, string name) => p.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });

    /// <summary>A grid row holding both cell texts (only visible grids count, so hidden tabs never match).</summary>
    protected ILocator Row(IPage p, string cell1, string cell2) => p.GetByRole(AriaRole.Row)
        .Filter(new() { Has = p.GetByRole(AriaRole.Gridcell, new() { Name = cell1, Exact = true }) })
        .Filter(new() { Has = p.GetByRole(AriaRole.Gridcell, new() { Name = cell2, Exact = true }) });

    protected ILocator Alert(IPage p, string text) => p.GetByRole(AriaRole.Alert).Filter(new() { HasTextString = text }).Last;

    protected ILocator WorkflowLink(IPage p, string caption) => p.GetByRole(AriaRole.Main).GetByRole(AriaRole.Link, new() { Name = caption, Exact = true });

    protected ILocator SelectedViewTab(IPage p) => p.GetByRole(AriaRole.Main).GetByRole(AriaRole.Tab, new() { Selected = true })
        .Filter(new() { Has = p.Locator(".xaf-close-tab-button:visible") });

    protected async Task Refresh(IPage p) => await p.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Refresh") }).ClickAsync();

    /// <summary>Open a navigation item (expanding its group first) and refresh it: a reused tab can hold stale rows.</summary>
    protected async Task Nav(IPage p, string group, string item)
    {
        var entry = p.GetByRole(AriaRole.Treeitem, new() { Name = item, Exact = true });
        if (!await entry.IsVisibleAsync()) await p.GetByRole(AriaRole.Application, new() { Name = group, Exact = true }).ClickAsync();
        await entry.ClickAsync();
        await Expect(SelectedViewTab(p)).ToContainTextAsync(item);
        await Refresh(p);
    }

    /// <summary>Pick a value in a DevExpress combo; its own dropdown is found through aria-controls (others may linger).</summary>
    protected async Task Pick(IPage p, string combo, string option)
    {
        var box = p.GetByRole(AriaRole.Combobox, new() { Name = combo, Exact = true }).Last;   // the topmost popup's
        // An ImmediatePostData combo re-renders after a pick, so a second pick can grab a dropdown that is being replaced:
        // on a timeout, close it and retry once with a fresh one.
        for (var attempt = 1; ; attempt++)
        {
            var timeout = attempt == 1 ? 5000 : S.TimeoutMs;
            await box.ClickAsync();
            await box.PressAsync("Alt+ArrowDown");
            try
            {
                // DevExpress 26.1.6 sets aria-controls only once the dropdown has opened (26.1.4 always had it): wait for the
                // open dropdown, then read it.
                await Expect(box).ToHaveAttributeAsync("aria-expanded", "true", new() { Timeout = timeout });
                await Expect(box).ToHaveAttributeAsync("aria-controls", new Regex(".+"), new() { Timeout = timeout });
                var list = await box.GetAttributeAsync("aria-controls");
                await p.Locator($"[id='{list}']").GetByRole(AriaRole.Option, new() { Name = option, Exact = true })
                    .ClickAsync(new() { Timeout = timeout });
                await Expect(box).ToHaveValueAsync(option, new() { Timeout = timeout });
                break;
            }
            // A click times out with System.TimeoutException, a Playwright assertion with PlaywrightException.
            catch (Exception e) when (attempt == 1 && e is TimeoutException or PlaywrightException)
            {
                await p.Keyboard.PressAsync("Escape");
                await Expect(box).ToHaveAttributeAsync("aria-expanded", "false");
            }
        }
    }

    /// <summary>The topmost popup.</summary>
    protected static ILocator Popup(IPage p) => p.GetByRole(AriaRole.Dialog).Last;

    /// <summary>Close the topmost popup of a definition's part; its edits already stand on the definition.</summary>
    protected async Task ClosePopup(IPage p, int remaining = 0)
    {
        await Popup(p).GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }).Last.ClickAsync();
        await Expect(p.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(remaining);
    }

    /// <summary>New in one of a definition's lists; it opens in a popup.</summary>
    protected async Task NewPart(IPage p, string list)
    {
        await p.GetByRole(AriaRole.Tab, new() { Name = list, Exact = true }).ClickAsync();
        await p.GetByRole(AriaRole.Tabpanel, new() { Name = list }).GetByRole(AriaRole.Button, new() { Name = "New", Exact = true }).ClickAsync();
        await Expect(Popup(p)).ToBeVisibleAsync();
    }

    /// <summary>Run a choice action: one item runs on click, several drop down.</summary>
    /// <summary>Run a choice action. Decide and Transition always open their menu (ShowItemsOnClick): wait for the item,
    /// never guess. Start workflow runs its only item on click, or drops down when there are several.</summary>
    protected async Task Choose(IPage p, string action, string item)
    {
        await Button(p, action).ClickAsync();
        var choice = p.Locator(".dxbl-dropdown:visible, .dxbl-popup:visible, [role=menu]:visible").GetByText(item, new() { Exact = true }).Last;
        if (action is "Decide" or "Transition")
        {
            // XSM-029: clicking a menu item within milliseconds of the menu appearing sometimes executed its neighbour
            // (Approve clicked, Reject executed; about 1 run in 8). A 300 ms pause avoided the observed misrouting in
            // repeated runs (32/32 with a pause); the underlying cause remains unconfirmed.
            try
            {
                await choice.WaitForAsync();
                await p.WaitForTimeoutAsync(300);
                await choice.ClickAsync();
            }
            catch (TimeoutException) { await Shot(p, $"zz-choose-{action}-{item}-failed"); throw; }
            return;
        }
        try { await choice.ClickAsync(new() { Timeout = 3000 }); }
        catch (TimeoutException) { }   // single item: the click already ran it
    }

    protected async Task Decide(IPage p, string outcome)
    {
        await Choose(p, "Decide", outcome);
        await Expect(Button(p, "Decide")).ToBeHiddenAsync();   // decided: no outcomes left for this task
    }

    protected async Task NewRequest(IPage p, string title, decimal amount)
    {
        await Nav(p, "Default", "Purchase Request");
        await Button(p, "New").ClickAsync();
        await p.GetByRole(AriaRole.Textbox, new() { Name = "Title" }).FillAsync(title);
        await p.GetByRole(AriaRole.Spinbutton, new() { Name = "Amount" }).FillAsync(amount.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await Button(p, "Save").ClickAsync();
        await Expect(Button(p, "Start workflow")).ToBeVisibleAsync();
    }

    protected async Task OpenRequest(IPage p, string title)
    {
        await Nav(p, "Default", "Purchase Request");
        await p.GetByRole(AriaRole.Gridcell, new() { Name = title, Exact = true }).ClickAsync();
        await Expect(SelectedViewTab(p)).ToContainTextAsync(title);
        await Refresh(p);   // the tab may be the one opened earlier
    }

    protected async Task OpenTask(IPage p, string subject, string stateKey)
    {
        await Nav(p, "Workflow", "Workflow Task");
        await Row(p, subject, stateKey).GetByRole(AriaRole.Gridcell, new() { Name = subject, Exact = true }).ClickAsync();
        try { await Expect(Button(p, "Decide")).ToBeVisibleAsync(); }
        catch (PlaywrightException) { await Shot(p, $"zz-open-task-{stateKey}-failed"); throw; }
    }

    protected string ShotPath(string name)
    {
        var dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, S.ScreenshotDir));
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, name + ".png");
    }

    protected async Task Shot(IPage p, string name)
    {
        var path = ShotPath(name);
        await p.ScreenshotAsync(new() { Path = path, Animations = ScreenshotAnimations.Disabled });
        TestContext.AddTestAttachment(path);
    }

    /// <summary>Close every closable tab (XAF restores a user's tabs at login; a session at the tab cap cannot open a view).</summary>
    protected async Task CloseAllTabs(IPage p)
    {
        var close = p.GetByRole(AriaRole.Main).Locator(".xaf-close-tab-button:visible");
        for (var n = await close.CountAsync(); n > 0; n = await close.CountAsync())
        {
            await close.First.ClickAsync();
            await Expect(close).ToHaveCountAsync(n - 1);
        }
    }
}
