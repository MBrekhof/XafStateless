using Microsoft.Playwright;

namespace XafStateless.E2E;

/// <summary>On a definition's view its parts open in a popup on the definition's own object space (CARD-3656): unsaved parts
/// can be opened, edits show on the definition at once, and the definition's Save stores everything.</summary>
public class DefinitionPartTests : DemoTest
{
    [Test]
    public async Task Unsaved_parts_open_in_a_popup_and_the_definition_saves_them()
    {
        SetDefaultExpectTimeout(S.TimeoutMs);
        await LogIn(Page, S.Designer);
        await CloseAllTabs(Page);
        await Nav(Page, "Workflow", "Workflow Definition");
        await Button(Page, "New").ClickAsync();
        var name = $"part-{Guid.NewGuid():N}"[..16];
        await Page.GetByRole(AriaRole.Textbox, new() { Name = "Name*" }).FillAsync(name);
        await Pick(Page, "Target Type Name*", "Purchase Request");

        try
        {
            // A new state on a definition that is itself not saved yet, with an effect on it.
            await NewPart(Page, "States");
            await Popup(Page).GetByRole(AriaRole.Textbox, new() { Name = "Key*" }).FillAsync("ask");
            await Popup(Page).GetByRole(AriaRole.Textbox, new() { Name = "Caption*" }).FillAsync("Ask");
            await Pick(Page, "Kind", "Task");
            await Pick(Page, "Task Role", "Approvers");
            await Shot(Page, "20-part-popup");
            await Popup(Page).GetByRole(AriaRole.Button, new() { Name = "New", Exact = true }).ClickAsync();
            await Expect(Page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(2);
            await Pick(Page, "Target*", "Approvers");
            await Popup(Page).GetByRole(AriaRole.Textbox, new() { Name = "Value", Exact = true }).FillAsync("Look at {Title}");
            await Shot(Page, "21-effect-popup");
            await ClosePopup(Page, 1);
            await Expect(Popup(Page).GetByRole(AriaRole.Gridcell, new() { Name = "Look at {Title}", Exact = true })).ToBeVisibleAsync();
            await ClosePopup(Page);

            // The definition shows it, unsaved; it opens again and takes another edit.
            await Expect(Row(Page, "ask", "Ask")).ToBeVisibleAsync();
            await Expect(Button(Page, "Save")).ToBeEnabledAsync();
            await Row(Page, "ask", "Ask").GetByRole(AriaRole.Gridcell, new() { Name = "Ask", Exact = true }).ClickAsync();
            await Expect(Popup(Page).GetByRole(AriaRole.Textbox, new() { Name = "Caption*" })).ToHaveValueAsync("Ask");
            await Popup(Page).GetByRole(AriaRole.Textbox, new() { Name = "Caption*" }).FillAsync("Ask them");
            await ClosePopup(Page);
            await Expect(Row(Page, "ask", "Ask them")).ToBeVisibleAsync();

            await NewPart(Page, "Transitions");
            await Pick(Page, "From Key*", "ask");
            await Popup(Page).GetByRole(AriaRole.Textbox, new() { Name = "Action name*" }).FillAsync("Again");
            await Pick(Page, "To Key*", "ask");
            await ClosePopup(Page);
            await Expect(Row(Page, "Again", "ask")).ToBeVisibleAsync();

            // One Save stores it all, and the view still works after it.
            await Button(Page, "Save").ClickAsync();
            await Expect(Button(Page, "Save")).ToBeDisabledAsync();
            await Refresh(Page);
            await Page.GetByRole(AriaRole.Tab, new() { Name = "States", Exact = true }).ClickAsync();
            await Row(Page, "ask", "Ask them").GetByRole(AriaRole.Gridcell, new() { Name = "ask", Exact = true }).ClickAsync();
            await Expect(Popup(Page).GetByRole(AriaRole.Combobox, new() { Name = "Task Role" })).ToHaveValueAsync("Approvers");
            await Expect(Popup(Page).GetByRole(AriaRole.Gridcell, new() { Name = "Look at {Title}", Exact = true })).ToBeVisibleAsync();
            await ClosePopup(Page);

            // Deleting the state in the list takes its transition along.
            await Row(Page, "ask", "Ask them").GetByRole(AriaRole.Checkbox).ClickAsync();
            await Page.GetByRole(AriaRole.Tabpanel, new() { Name = "States" }).GetByRole(AriaRole.Button, new() { Name = "Delete", Exact = true }).ClickAsync();
            await Popup(Page).GetByRole(AriaRole.Button, new() { NameRegex = new("^(Yes|OK|Delete)$") }).ClickAsync();
            await Expect(Row(Page, "ask", "Ask them")).ToHaveCountAsync(0);
            await Page.GetByRole(AriaRole.Tab, new() { Name = "Transitions", Exact = true }).ClickAsync();
            await Expect(Page.GetByRole(AriaRole.Tabpanel, new() { Name = "Transitions" }).GetByText("No data to display")).ToBeVisibleAsync();
        }
        catch { await Shot(Page, "zz-part-failed"); throw; }
    }
}
