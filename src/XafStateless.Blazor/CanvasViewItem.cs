using DevExpress.ExpressApp;
using DevExpress.ExpressApp.Blazor;
using DevExpress.ExpressApp.Blazor.Components;
using DevExpress.ExpressApp.Blazor.Components.Models;
using DevExpress.ExpressApp.Editors;
using DevExpress.ExpressApp.Model;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using XafStateless.Engine;
using XafStateless.Module.BusinessObjects;
using XafStateless.Module.Controllers;
using XafStateless.Module.Services;

namespace XafStateless.Blazor;

public interface IModelCanvasViewItem : IModelViewItem;

/// <summary>The graphical designer on a WorkflowDefinition (CARD-3656): states as boxes, transitions as arrows, edited in place.
/// Every edit goes through <see cref="DefinitionEdit"/> on the view's object space, so the lists, validation and Save see it like
/// a form edit. The definition's controller validates on every change and pushes the result here, which redraws.</summary>
[ViewItem(typeof(IModelCanvasViewItem))]
public sealed class CanvasViewItem(IModelViewItem model, Type objectType) :
    ViewItem(objectType, model.Id), IComponentContentHolder, IComplexViewItem, IDefinitionValidationListener
{
    CanvasModel? componentModel;
    IObjectSpace? objectSpace;
    XafApplication? application;
    DefinitionResult? validation;

    CanvasModel ComponentModel => componentModel ??= new CanvasModel { Owner = this, Graph = CanvasGraph.Empty };
    WorkflowDefinition? Definition => View?.CurrentObject as WorkflowDefinition;
    bool ReadOnly => Definition is not { State: DefinitionState.Draft } || View is not { } view || !view.AllowEdit;

    RenderFragment IComponentContentHolder.ComponentContent =>
        ComponentModelObserver.Create(ComponentModel, ComponentModel.GetComponentContent());

    void IComplexViewItem.Setup(IObjectSpace objectSpace, XafApplication application)
    {
        (this.objectSpace, this.application) = (objectSpace, application);
        objectSpace.Committed += ObjectSpace_Committed;
        objectSpace.Reloaded += ObjectSpace_Committed;
    }

    protected override object CreateControlCore()
    {
        Update();
        return ComponentModel;
    }

    protected override void OnCurrentObjectChanged()
    {
        base.OnCurrentObjectChanged();
        Update();
    }

    void ObjectSpace_Committed(object? sender, EventArgs e) => Update();

    public void OnValidated(DefinitionResult? result)
    {
        validation = result;
        Update();
    }

    void Update()
    {
        if (Definition is not { } d || objectSpace is not { } os) { ComponentModel.Graph = CanvasGraph.Empty; return; }
        var problems = (validation?.Findings ?? []).Where(f => f.State != null).ToLookup(f => f.State, f => f.Message);
        var idOf = new Dictionary<string, string>();   // a draft may hold duplicate keys: the first one gets the arrows
        var nodes = new List<CanvasNode>();
        foreach (var (s, (x, y)) in DefinitionEdit.Positions(os, d))
        {
            var key = s.Key ?? "";
            idOf.TryAdd(key, IdOf(s));
            var problem = problems.Contains(key) ? string.Join("; ", problems[key]) : null;
            var css = WorkflowMermaid.StyleOf(s.Kind).Split(',').Select(p => p.Split(':')).ToDictionary(p => p[0], p => p[1]);
            nodes.Add(new(IdOf(s), string.IsNullOrWhiteSpace(s.Caption) ? key : s.Caption, s.Kind.ToString(), x, y, key != "" && key == d.InitialStateKey, problem,
                css["fill"], css["stroke"], css.GetValueOrDefault("color", "#27272a")));
        }
        // An arrow needs both ends; a transition to or from an unknown key is in the validation messages.
        var edges = DefinitionEdit.Transitions(os, d).OrderBy(t => t.Order)
            .Where(t => idOf.ContainsKey(t.FromKey ?? "") && idOf.ContainsKey(t.ToKey ?? ""))
            .Select(t => new CanvasEdge(IdOf(t), idOf[t.FromKey ?? ""], idOf[t.ToKey ?? ""], t.Trigger ?? "")).ToList();
        ComponentModel.Graph = new(nodes, edges, ReadOnly);
    }

    static string IdOf(object part) => part switch { WorkflowState s => s.ID.ToString(), WorkflowTransition t => t.ID.ToString(), _ => "" };

    // ---- edits, called by the component; ids come from the browser, so each is looked up in this definition ----

    internal string? Add(int x, int y) => Edit((os, d) =>
    {
        var state = DefinitionEdit.AddState(os, d, x, y);
        Open(state);
        return IdOf(state);
    });

    internal void Move(string id, int x, int y) => Edit((os, d) => { if (State(os, d, id) is { } s) DefinitionEdit.Move(os, d, s, x, y); return id; });

    internal string? Connect(string from, string to) => Edit((os, d) =>
        State(os, d, from) is { } a && State(os, d, to) is { } b ? IdOf(DefinitionEdit.Connect(os, d, a, b, application!.ServiceProvider.GetRequiredService<WorkflowJobCatalog>())) : null);

    internal void Reconnect(string id, string to) => Edit((os, d) =>
    {
        if (Part(os, d, id) is WorkflowTransition t && State(os, d, to) is { } s) DefinitionEdit.Reconnect(d, t, s);
        return id;
    });

    internal void Delete(string id) => Edit((os, d) => { if (Part(os, d, id) is { } part) DefinitionEdit.Delete(os, d, part); return id; });

    internal void SetInitial(string id) => Edit((os, d) => { if (State(os, d, id) is { } s) DefinitionEdit.SetInitial(d, s); return id; });

    /// <summary>The part's own view in a popup; on a read-only definition it shows read-only.</summary>
    internal void Open(string id)
    {
        if (Definition is { } d && objectSpace is { } os && Part(os, d, id) is { } part) Open(part);
    }

    void Open(object part)
    {
        var parameters = new ShowViewParameters();
        DefinitionPartController.Show(application!, View, part, parameters);
        application!.ShowViewStrategy.ShowView(parameters, new ShowViewSource(null, null));
    }

    string? Edit(Func<IObjectSpace, WorkflowDefinition, string?> edit)
    {
        if (ReadOnly || objectSpace is not { } os || Definition is not { } d) { Update(); return null; }   // Update: undo what the browser drew
        try
        {
            return edit(os, d);
        }
        catch (Exception ex)   // these calls come from the browser, outside XAF's own error handling
        {
            application!.ShowViewStrategy.ShowMessage(ex.Message, InformationType.Error);
            return null;
        }
        finally { Update(); }
    }

    static object? Part(IObjectSpace os, WorkflowDefinition d, string id) =>
        (object?)State(os, d, id) ?? DefinitionEdit.Transitions(os, d).FirstOrDefault(t => IdOf(t) == id);

    static WorkflowState? State(IObjectSpace os, WorkflowDefinition d, string id) => DefinitionEdit.States(os, d).FirstOrDefault(s => IdOf(s) == id);

    protected override void Dispose(bool disposing)
    {
        if (objectSpace != null) { objectSpace.Committed -= ObjectSpace_Committed; objectSpace.Reloaded -= ObjectSpace_Committed; }
        base.Dispose(disposing);
    }
}
