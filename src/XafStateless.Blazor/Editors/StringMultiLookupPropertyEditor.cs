using DevExpress.ExpressApp;
using DevExpress.ExpressApp.Blazor.Components.Models;
using DevExpress.ExpressApp.Blazor.Editors;
using DevExpress.ExpressApp.Editors;
using DevExpress.ExpressApp.Model;
using Microsoft.AspNetCore.Components;
using XafStateless.Module.Services;

namespace XafStateless.Blazor.Editors;

/// <summary>Several strings picked from <see cref="IStringLookupSource.LookupValues"/>, stored joined with
/// <see cref="StringLookup.Separator"/>. A tag box in detail views, plain text in list cells (the base class's).</summary>
[PropertyEditor(typeof(string), StringLookup.Multi, false)]
public class StringMultiLookupPropertyEditor(Type objectType, IModelMemberViewItem model) : BlazorPropertyEditorBase(objectType, model), IComplexViewItem
{
    Func<IReadOnlyList<string>> roleNames = () => [], actionNames = () => [];

    public void Setup(IObjectSpace objectSpace, XafApplication application) =>
        (roleNames, actionNames) = (StringLookup.RoleNames(application.ServiceProvider), StringLookup.ActionNames(application.ServiceProvider));

    public override StringMultiLookupEditModel ComponentModel => (StringMultiLookupEditModel)base.ComponentModel;

    protected override IComponentModel CreateComponentModel()
    {
        var model = new StringMultiLookupEditModel { LookupItems = [] };
        model.ValueChanged = EventCallback.Factory.Create<string>(this, value =>
        {
            model.Value = value;
            OnControlValueChanged();
            WriteValue();
        });
        return model;
    }

    protected override void ReadValueCore()
    {
        base.ReadValueCore();
        ComponentModel.Value = (string?)PropertyValue;
        ComponentModel.LookupItems = (CurrentObject as IStringLookupSource)?.LookupValues(PropertyName, roleNames, actionNames).ToList() ?? [];
    }

    protected override object? GetControlValueCore() => ComponentModel.Value;

    protected override void ApplyReadOnly()
    {
        base.ApplyReadOnly();
        if (ComponentModel != null) ComponentModel.ReadOnly = !AllowEdit;
    }
}
