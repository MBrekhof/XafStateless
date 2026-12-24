using DevExpress.ExpressApp;
using DevExpress.ExpressApp.Actions;
using DevExpress.ExpressApp.Security;
using DevExpress.Persistent.Base;
using Microsoft.Extensions.DependencyInjection;
using XafStateless.Module.BusinessObjects;
using XafStateless.Module.Services;

namespace XafStateless.Module.Controllers;

/// <summary>The Background work list (CARD-3680): read-only, with Try again for failed work no workflow waited for.</summary>
public sealed class WorkflowJobRunController : ObjectViewController<ObjectView, WorkflowJobRun>
{
    public const string TryAgainId = "Workflow.TryAgain";
    const string Key = "RuntimeOwned";

    readonly SimpleAction tryAgain;

    public WorkflowJobRunController()
    {
        tryAgain = new SimpleAction(this, TryAgainId, PredefinedCategory.Edit)
        {
            Caption = "Try again",
            SelectionDependencyType = SelectionDependencyType.RequireMultipleObjects,
            TargetObjectsCriteria = $"[{nameof(WorkflowJobRun.State)}] = ##Enum#{typeof(JobRunState).FullName},{nameof(JobRunState.Failed)}# And Not [{nameof(WorkflowJobRun.WorkflowWaits)}]",
        };
        tryAgain.Execute += (_, e) =>
        {
            var runner = Application.ServiceProvider.GetRequiredService<WorkflowJobRunner>();
            var ids = e.SelectedObjects.Cast<object>().Select(o => (Guid)ObjectSpace.GetKeyValue(o)).ToList();
            WorkflowCommand.Run(Application, View, c =>
            {
                var results = ids.Select(id => runner.TryAgain(c, id)).ToList();
                return results.FirstOrDefault(r => !r.Ok) ?? results[0];
            });
        };
    }

    protected override void OnActivated()
    {
        base.OnActivated();
        View.AllowEdit[Key] = false;   // the guard refuses any other write, for every role
        View.AllowNew[Key] = false;
        tryAgain.Active["Write"] = Application.Security is not IRequestSecurityStrategy security || security.CanWrite(typeof(WorkflowJobRun), ObjectSpace);
    }

    protected override void OnDeactivated()
    {
        View.AllowEdit.RemoveItem(Key);
        View.AllowNew.RemoveItem(Key);
        base.OnDeactivated();
    }
}
