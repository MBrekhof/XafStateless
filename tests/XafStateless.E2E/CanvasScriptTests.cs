using Microsoft.Playwright;
using Microsoft.Playwright.NUnit;

namespace XafStateless.E2E;

/// <summary>The shipped canvas.js on a blank page (CARD-3656), so it needs no demo: texts draw as text, arrows between the
/// same steps stay apart, and zoom, pan and a cancelled click report no edit.</summary>
public class CanvasScriptTests : PageTest
{
    const string Origin = "http://canvas.test/", Markup = "<img src=//example.invalid/x.png>";
    readonly List<string> requests = [];

    static string Script()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "XafStateless.slnx")))
                return File.ReadAllText(Path.Combine(dir.FullName, "src", "XafStateless.Blazor", "wwwroot", "canvas.js"));
        throw new InvalidOperationException("XafStateless.slnx not found above " + AppContext.BaseDirectory);
    }

    static object Node(string id, int x, int y, string? caption = null) =>
        new { id, caption = caption ?? id, kind = "Manual", x, y, initial = id == "a", problem = (string?)null, fill = "#e3f2fd", stroke = "#1e88e5", color = "#0d2a4a" };

    static object Edge(string id, string from, string to, string? label = null) => new { id, from, to, label = label ?? id };

    async Task Draw(object graph)
    {
        requests.Clear();
        await Page.RouteAsync("**/*", async route =>
        {
            if (route.Request.Url == Origin)
                await route.FulfillAsync(new()
                {
                    ContentType = "text/html",
                    Body = "<!doctype html><style>#c{position:relative;width:900px;height:460px;overflow:hidden}.layer,.node,svg{position:absolute;left:0;top:0}"
                        + ".layer{transform-origin:0 0}svg{width:1px;height:1px;overflow:visible}.node{width:180px;height:60px;box-sizing:border-box}"
                        + ".hit{fill:none;stroke:transparent;stroke-width:16;pointer-events:stroke}</style><div id=c></div>",
                });
            else if (route.Request.Url == Origin + "canvas.js") await route.FulfillAsync(new() { ContentType = "text/javascript", Body = Script() });
            else { requests.Add(route.Request.Url); await route.AbortAsync(); }
        });
        await Page.GotoAsync(Origin);
        await Page.EvaluateAsync("""
            async graph => {
                window.calls = [];
                const { create } = await import("/canvas.js");
                window.canvas = create(document.getElementById("c"), { invokeMethodAsync: async (...a) => { window.calls.push(a); } });
                window.canvas.render(graph, null);
            }
            """, graph);
    }

    Task<string[]> Calls() => Page.EvaluateAsync<string[]>("() => window.calls.map(c => c[0])");

    [Test]
    public async Task Markup_draws_as_text()
    {
        await Draw(new { nodes = new[] { Node("a", 0, 0, Markup), Node("b", 300, 0) }, edges = new[] { Edge("e", "a", "b", Markup) }, readOnly = false });
        await Expect(Page.Locator(".node .caption").First).ToHaveTextAsync(Markup);
        await Expect(Page.Locator(".edge text")).ToHaveTextAsync(Markup);
        await Expect(Page.Locator("#c img")).ToHaveCountAsync(0);
        Assert.That(requests, Is.Empty);
    }

    [Test]
    public async Task Arrows_between_the_same_steps_are_drawn_apart()
    {
        // Two forward, two back, two to itself; and the same between steps above each other.
        string[][] pairs = [["a", "b"], ["a", "b"], ["b", "a"], ["b", "a"], ["a", "a"], ["a", "a"], ["a", "c"], ["a", "c"], ["c", "a"], ["c", "a"]];
        await Draw(new
        {
            nodes = new[] { Node("a", 0, 0), Node("b", 300, 0), Node("c", 0, 240) },
            edges = pairs.Select((p, i) => Edge($"e{i}", p[0], p[1])).ToArray(),
            readOnly = true,
        });
        await Expect(Page.Locator(".edge")).ToHaveCountAsync(pairs.Length);
        var labels = await Page.EvaluateAsync<float[][]>("() => [...document.querySelectorAll('.edge text')].map(t => [+t.getAttribute('x'), +t.getAttribute('y')])");
        for (var i = 0; i < labels.Length; i++)
            for (var j = 0; j < i; j++)
                Assert.That(Math.Abs(labels[i][0] - labels[j][0]) + Math.Abs(labels[i][1] - labels[j][1]), Is.GreaterThan(14), $"labels of e{i} and e{j}");
    }

    [Test]
    public async Task Looking_around_edits_nothing_and_a_read_only_workflow_stays_put()
    {
        await Draw(new { nodes = new[] { Node("a", 0, 0), Node("b", 300, 0) }, edges = new[] { Edge("e", "a", "b") }, readOnly = true });
        var canvas = (await Page.Locator("#c").BoundingBoxAsync())!;
        Task<float> Scale() => Page.EvaluateAsync<float>("() => document.querySelector('.node').getBoundingClientRect().width / 180");
        var scale = await Scale();

        await Page.Mouse.MoveAsync(canvas.X + 20, canvas.Y + 20);
        await Page.Mouse.WheelAsync(0, -200);
        Assert.That(await Scale(), Is.EqualTo(scale).Within(0.01), "a plain wheel scrolls the page");
        await Page.Keyboard.DownAsync("Control");
        await Page.Mouse.WheelAsync(0, -200);
        await Page.Keyboard.UpAsync("Control");
        await DemoTest.Until("Ctrl + wheel zooms in", async () => await Scale() > scale * 1.2);
        await Page.EvaluateAsync("() => window.canvas.fit()");
        Assert.That(await Scale(), Is.EqualTo(scale).Within(0.01));

        var x = (await Page.Locator(".node").First.BoundingBoxAsync())!.X;   // pan
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(canvas.X + 80, canvas.Y + 20, new() { Steps = 4 });
        await Page.Mouse.UpAsync();
        Assert.That((await Page.Locator(".node").First.BoundingBoxAsync())!.X, Is.EqualTo(x + 60).Within(1));

        await Page.Locator(".node").First.DragToAsync(Page.Locator(".node").Last);
        await Page.Keyboard.PressAsync("Delete");
        await Page.Keyboard.PressAsync("ArrowRight");
        Assert.That(await Calls(), Is.All.EqualTo("OnSelect"));
        await Page.Keyboard.PressAsync("Enter");
        Assert.That(await Calls(), Has.Some.EqualTo("OnOpen"));
    }

    [Test]
    public async Task A_render_during_a_drag_waits_for_its_end()
    {
        var graph = new { nodes = new[] { Node("a", 0, 0), Node("b", 300, 0) }, edges = new[] { Edge("e", "a", "b") }, readOnly = false };
        await Draw(graph);
        var box = (await Page.Locator(".node").First.BoundingBoxAsync())!;
        await Page.Mouse.MoveAsync(box.X + 40, box.Y + 20);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(box.X + 40, box.Y + 100, new() { Steps = 4 });
        await Page.EvaluateAsync("graph => window.canvas.render(graph, null)", graph);
        Assert.That((await Page.Locator(".node").First.BoundingBoxAsync())!.Y, Is.EqualTo(box.Y + 80).Within(2));
        await Page.Mouse.UpAsync();
        Assert.That(await Calls(), Is.EqualTo(new[] { "OnSelect", "OnMove" }));
        Assert.That(await Page.EvaluateAsync<int>("() => window.calls.at(-1)[3]"), Is.EqualTo(80).Within(2));
    }
}
