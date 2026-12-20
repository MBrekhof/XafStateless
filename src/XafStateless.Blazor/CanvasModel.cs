using DevExpress.ExpressApp.Blazor.Components.Models;

namespace XafStateless.Blazor;

/// <summary>What the canvas draws; canvas.js gets it as JSON. Ids are the entities' keys.</summary>
public sealed record CanvasGraph(IReadOnlyList<CanvasNode> Nodes, IReadOnlyList<CanvasEdge> Edges, bool ReadOnly)
{
    public static readonly CanvasGraph Empty = new([], [], true);
}

public sealed record CanvasNode(string Id, string Caption, string Kind, int X, int Y, bool Initial, string? Problem, string Fill, string Stroke, string Color);

public sealed record CanvasEdge(string Id, string From, string To, string Label);

/// <summary>Component model of <see cref="Canvas"/>; property names match its [Parameter]s (XAF maps them by name).</summary>
public class CanvasModel : ComponentModelBase
{
    public CanvasGraph Graph { get => GetPropertyValue<CanvasGraph>(); set => SetPropertyValue(value); }
    public CanvasViewItem Owner { get => GetPropertyValue<CanvasViewItem>(); set => SetPropertyValue(value); }
    public override Type ComponentType => typeof(Canvas);
}
