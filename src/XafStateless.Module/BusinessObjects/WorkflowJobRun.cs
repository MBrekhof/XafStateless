using System.ComponentModel;
using DevExpress.ExpressApp.DC;
using DevExpress.ExpressApp.Model;
using DevExpress.Persistent.Base;
using DevExpress.Persistent.BaseImpl.EF;

namespace XafStateless.Module.BusinessObjects;

/// <summary>Stored as numbers: append only. Skipped: a mail whose recipient may no longer get it.</summary>
public enum JobRunState { Pending, Done, Failed, Skipped }

/// <summary>One piece of background work (CARD-3680): a job a Start job effect, or one mail a Send email effect asked for, written in the save of the state change and
/// run afterwards by <see cref="Services.WorkflowJobRunner"/>. Runtime-owned: DefinitionGuard refuses every other write.</summary>
[NavigationItem("Workflow"), ImageName("BO_Scheduler"), XafDisplayName("Background work")]
[DefaultProperty(nameof(Subject))]
public class WorkflowJobRun : BaseObject
{
    public virtual string Subject { get; set; } = "";   // display text of the record, as on a task
    public virtual string Job { get; set; } = "";
    /// <summary>A mail: who gets it. A user's name, the field with the address (<c>[ContactEmail]</c>, never what it holds) or the fixed address.</summary>
    public virtual string? Recipient { get; set; }
    /// <summary>A mail: the effect's Target, to check the recipient again before sending. Null: the row is a job.</summary>
    [VisibleInListView(false), VisibleInDetailView(false)] public virtual string? Target { get; set; }
    [VisibleInListView(false), VisibleInDetailView(false)] public virtual Guid? UserId { get; set; }
    [VisibleInListView(false)] public virtual string? MailSubject { get; set; }
    /// <summary>The job's argument or the mail's text, as the designer wrote it. The filled text is in the shadow column <see cref="Services.WorkflowJobRunner.ArgumentColumn"/>:
    /// it may hold values a reader of this list may not see.</summary>
    [VisibleInListView(false)] public virtual string Argument { get; set; } = "";
    public virtual JobRunState State { get; set; }
    public virtual int Attempts { get; set; }
    public virtual string? Outcome { get; set; }
    public virtual string? Message { get; set; }
    /// <summary>Started by a Background state: the workflow waits for it (while <see cref="WorkflowInstance.JobRunId"/> is this row).</summary>
    public virtual bool WorkflowWaits { get; set; }
    [ModelDefault("DisplayFormat", "{0:g}")] public virtual DateTime CreatedUtc { get; set; }
    [ModelDefault("DisplayFormat", "{0:g}")] public virtual DateTime? FinishedUtc { get; set; }
    /// <summary>When the runner must look at the row again: to run it, to run it again, or to continue the workflow with its result.
    /// Null: never.</summary>
    [VisibleInListView(false)] public virtual DateTime? DueUtc { get; set; }
    [VisibleInListView(false)] public virtual string StateKey { get; set; } = "";
    [VisibleInListView(false)] public virtual WorkflowInstance? Instance { get; set; }
}
