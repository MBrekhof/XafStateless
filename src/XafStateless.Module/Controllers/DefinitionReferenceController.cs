using DevExpress.ExpressApp;
using XafStateless.Module.BusinessObjects;
using XafStateless.Module.Services;

namespace XafStateless.Module.Controllers;

/// <summary>Transitions and the initial state refer to a state by its key: when a state of the draft on screen is renamed or
/// deleted, in a form or on the canvas, they follow (CARD-3656).</summary>
public sealed class DefinitionReferenceController : ObjectViewController<DetailView, WorkflowDefinition>
{
    protected override void OnActivated()
    {
        base.OnActivated();
        ObjectSpace.ObjectChanged += ObjectSpace_ObjectChanged;
        ObjectSpace.ObjectDeleted += ObjectSpace_ObjectDeleted;
    }

    protected override void OnDeactivated()
    {
        ObjectSpace.ObjectChanged -= ObjectSpace_ObjectChanged;
        ObjectSpace.ObjectDeleted -= ObjectSpace_ObjectDeleted;
        base.OnDeactivated();
    }

    void ObjectSpace_ObjectChanged(object? sender, ObjectChangedEventArgs e)
    {
        if (e.Object is WorkflowState s && e.PropertyName == nameof(WorkflowState.Key) && ViewCurrentObject is { } d && s.Definition == d)
            DefinitionEdit.Renamed(ObjectSpace, d, s, e.OldValue as string);
    }

    void ObjectSpace_ObjectDeleted(object? sender, ObjectsManipulatingEventArgs e)
    {
        if (ViewCurrentObject is not { } d) return;
        foreach (var s in e.Objects.OfType<WorkflowState>().ToList()) DefinitionEdit.Deleted(ObjectSpace, d, s);
    }
}
