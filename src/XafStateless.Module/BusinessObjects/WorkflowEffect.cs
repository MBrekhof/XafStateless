using DevExpress.ExpressApp;
using DevExpress.ExpressApp.ConditionalAppearance;
using DevExpress.ExpressApp.DC;
using DevExpress.ExpressApp.Editors;
using DevExpress.ExpressApp.Model;
using DevExpress.Persistent.Base;
using DevExpress.Persistent.BaseImpl.EF;
using DevExpress.Persistent.Validation;
using XafStateless.Engine;
using XafStateless.Module.Services;

namespace XafStateless.Module.BusinessObjects;

[Appearance("WorkflowEffect.MailSubject", AppearanceItemType = "ViewItem", TargetItems = nameof(MailSubject), Context = "DetailView",
    Criteria = "Kind != ##Enum#XafStateless.Engine.EffectKind,SendEmail#", Visibility = ViewItemVisibility.Hide)]
public class WorkflowEffect : BaseObject, IStringLookupSource
{
    public virtual WorkflowState? State { get; set; }
    public virtual int Order { get; set; }
    [ImmediatePostData] public virtual EffectKind Kind { get; set; }
    [RuleRequiredField, ImmediatePostData, EditorAlias(StringLookup.Single)] public virtual string Target { get; set; } = "";
    /// <summary>Send email to a fixed address: the address.</summary>
    [VisibleInListView(false)] public virtual string? Address { get; set; }
    /// <summary>Send email: the subject line. The text is in <see cref="Value"/>.</summary>
    [VisibleInListView(false)] public virtual string? MailSubject { get; set; }
    [ModelDefault("RowCount", "3")] public virtual string Value { get; set; } = "";   // a mail has more than one line

    /// <summary>A method, not a criteria: XAF reads a text that starts with '@' in a rule's criteria as a parameter.</summary>
    [Appearance("WorkflowEffect.Address", AppearanceItemType = "ViewItem", TargetItems = nameof(Address), Context = "DetailView", Visibility = ViewItemVisibility.Hide)]
    public bool HasNoAddress() => Kind != EffectKind.SendEmail || Target != EffectDef.FixedAddress;

    public IEnumerable<string> LookupValues(string memberName, Func<IReadOnlyList<string>> roleNames) => LookupValues(memberName, roleNames, () => []);

    public IEnumerable<string> LookupValues(string memberName, Func<IReadOnlyList<string>> roleNames, Func<IReadOnlyList<string>> actionNames) =>
        LookupValues(memberName, new HostLookups(roleNames, actionNames, () => [], _ => null));

    /// <summary>Target: the requester, the subject's user members and role names for Notify, for Send email also the text members the host
    /// released (<c>[Member]</c>) and the fixed address, the host's action names for RunAction, its job names for
    /// StartJob, the subject's scalars and
    /// references for SetField (a reference is set by an expression, <c>=[Project.Manager]</c>; CARD-2895), its counters for Increment.</summary>
    public IEnumerable<string> LookupValues(string memberName, HostLookups host) =>
        memberName != nameof(Target) ? []
        : Kind switch
        {
            EffectKind.Notify => [EffectDef.Requester, .. WorkflowState.UserTargets(State?.Definition), .. host.RoleNames()],
            EffectKind.SendEmail => [EffectDef.Requester, .. WorkflowState.UserTargets(State?.Definition), .. OutsideTargets(host), .. host.RoleNames()],
            EffectKind.RunAction => host.ActionNames(),
            EffectKind.StartJob => host.JobNames(),
            EffectKind.RunRules => State?.Definition?.RuleSets.Select(r => r.Key).Where(k => !string.IsNullOrWhiteSpace(k)) ?? [],
            _ => XafTypesInfo.Instance.FindTypeInfo(State?.Definition?.TargetTypeName ?? "") is { } target
                ? (Kind == EffectKind.Increment ? WorkflowMembers.Counters(target) : WorkflowMembers.Lockable(target)).Select(m => m.Name)
                : [],
        };

    public string LookupText(string memberName, string value) => memberName == nameof(Target) && value == EffectDef.FixedAddress ? "Fixed address" : value;

    IEnumerable<string> OutsideTargets(HostLookups host)
    {
        if (XafTypesInfo.Instance.FindTypeInfo(State?.Definition?.TargetTypeName ?? "") is not { } type || host.OutsideFields(type.Type) is not { } released) return [];
        return [.. released.Where(p => type.FindMember(p)?.MemberType == typeof(string)).Order(StringComparer.Ordinal).Select(p => $"[{p}]"), EffectDef.FixedAddress];
    }
}
