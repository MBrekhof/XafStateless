using DevExpress.ExpressApp;
using DevExpress.ExpressApp.Actions;
using DevExpress.ExpressApp.SystemModule;
using XafStateless.Module.BusinessObjects;

namespace XafStateless.Module.Controllers;

/// <summary>On a definition's view, its parts (states, transitions, effects, rule sets and their rows) open in a popup on the
/// definition's own object space, from the lists and from the canvas alike (CARD-3656). XAF's default is a tab with its own
/// DbContext: that one cannot see unsaved parts, and its save makes the definition's own pending save a lost race.
/// Edits apply at once, as in the definition's own fields; the definition's Save stores them, leaving without it discards them.</summary>
public sealed class DefinitionPartController : ViewController<ListView>
{
    static readonly Type[] Parts =
        [typeof(WorkflowState), typeof(WorkflowTransition), typeof(WorkflowEffect), typeof(WorkflowRuleSet), typeof(WorkflowRuleParam), typeof(WorkflowRule)];

    NewObjectViewController? newObject;
    ListViewProcessCurrentObjectController? open;

    public DefinitionPartController() => TargetViewNesting = Nesting.Nested;

    /// <summary>The definition whose root view owns <paramref name="os"/>; null when the part is shown anywhere else.</summary>
    static WorkflowDefinition? Definition(IObjectSpace os) => (os.Owner as DetailView)?.CurrentObject as WorkflowDefinition;

    protected override void OnActivated()
    {
        base.OnActivated();
        if (!Parts.Contains(View.ObjectTypeInfo.Type)) return;
        newObject = Frame.GetController<NewObjectViewController>();
        open = Frame.GetController<ListViewProcessCurrentObjectController>();
        if (newObject != null)
        {
            newObject.ObjectCreating += NewObject_ObjectCreating;
            newObject.NewObjectAction.Execute += NewObject_Execute;   // after the controller's own handler, which creates the view
        }
        if (open != null) open.CustomProcessSelectedItem += Open_CustomProcessSelectedItem;
    }

    protected override void OnDeactivated()
    {
        if (newObject != null)
        {
            newObject.ObjectCreating -= NewObject_ObjectCreating;
            newObject.NewObjectAction.Execute -= NewObject_Execute;
        }
        if (open != null) open.CustomProcessSelectedItem -= Open_CustomProcessSelectedItem;
        (newObject, open) = (null, null);
        base.OnDeactivated();
    }

    void NewObject_ObjectCreating(object? sender, ObjectCreatingEventArgs e)
    {
        if (Definition(ObjectSpace) == null || e.ObjectSpace == ObjectSpace) return;
        e.ObjectSpace.Dispose();   // the one XAF made for a tab
        e.ObjectSpace = ObjectSpace;
    }

    void NewObject_Execute(object? sender, SingleChoiceActionExecuteEventArgs e)
    {
        if (Definition(ObjectSpace) != null && e.ShowViewParameters.CreatedView is DetailView view && view.ObjectSpace == ObjectSpace) AsPopup(Application, e.ShowViewParameters);
    }

    void Open_CustomProcessSelectedItem(object? sender, CustomProcessListViewSelectedItemEventArgs e)
    {
        if (Definition(ObjectSpace) == null || e.InnerArgs.CurrentObject is not { } part) return;
        e.Handled = true;
        Show(Application, View, part, e.InnerArgs.ShowViewParameters);
    }

    /// <summary>Opens <paramref name="part"/> in the popup; <paramref name="source"/> is a view on the definition's object space.</summary>
    public static void Show(XafApplication application, View source, object part, ShowViewParameters parameters)
    {
        parameters.CreatedView = application.CreateDetailView(source.ObjectSpace, part, source);   // same object space: not a root view
        AsPopup(application, parameters);
    }

    static void AsPopup(XafApplication application, ShowViewParameters parameters)
    {
        var view = parameters.CreatedView;
        if (Definition(view.ObjectSpace) is { } d && d.State != DefinitionState.Draft)
        {
            view.AllowEdit["NotDraft"] = false;
            view.AllowDelete["NotDraft"] = false;
        }
        var dialog = application.CreateController<DialogController>();
        dialog.SaveOnAccept = false;
        dialog.AcceptAction.Caption = "Close";
        dialog.CancelAction.Active["EditsApplyAtOnce"] = false;
        parameters.Controllers.Add(dialog);
        parameters.TargetWindow = TargetWindow.NewModalWindow;
    }
}
