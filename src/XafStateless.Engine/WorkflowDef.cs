namespace XafStateless.Engine;

/// <summary>Background: the workflow waits here for the job its <see cref="EffectKind.StartJob"/> effect starts, and leaves by the
/// transition named after the job's outcome (CARD-3680). Stored as numbers: append only.</summary>
public enum StateKind { Manual, Task, Wait, Decision, Final, Background }

/// <summary>Notify: Target = role, <see cref="EffectDef.Requester"/> or a user member as <c>@Member</c>, Value = text with {Member} placeholders. SetField: Target = member,
/// Value = the new value as text. Increment: Target = a whole-number or decimal member, Value = the step as text ("" = 1), so a
/// workflow can count attempts and a Decision can limit them (XSM-031). RunAction: Target = the name of an action the host
/// registered, Value = its argument with {Member} placeholders; the action runs in the transition's commit and may change
/// other records than the subject (XSM-032). RunRules: Target = the Key of a <see cref="RuleSetDef"/> on the definition (XSM-035).
/// StartJob: Target = the name of a job the host registered, Value = its argument with {Member} placeholders; the job runs after
/// the transition is saved. On a Background state the workflow waits for it, on any other it continues at once (CARD-3680).
/// SendEmail: Target = a recipient as for Notify, a text member holding an address as <c>[Member]</c>, or <see cref="EffectDef.FixedAddress"/>;
/// <see cref="EffectDef.MailSubject"/> and Value = the mail with {Member} placeholders. Sent after the save; no workflow waits for it.
/// Stored as numbers: append only.</summary>
public enum EffectKind { Notify, SetField, Increment, RunAction, RunRules, StartJob, SendEmail }

public sealed record EffectDef(EffectKind Kind, string Target, string Value)
{
    /// <summary>SendEmail: the subject line, with {Member} placeholders.</summary>
    public string? MailSubject { get; init; }

    /// <summary>SendEmail to <see cref="FixedAddress"/>: the address.</summary>
    public string? Address { get; init; }

    /// <summary>The SendEmail target whose address is typed in <see cref="Address"/>. No member has this name: it is a C# keyword.</summary>
    public const string FixedAddress = "@fixed";

    /// <summary>The text member a SendEmail target <c>[Member]</c> takes the address from; null for any other target.</summary>
    public static string? AddressField(string? target) => target is ['[', .. { Length: > 0 } field, ']'] ? field : null;

    /// <summary>A mail to an address no user stands behind, so no permissions can be checked: the host releases what it may show.</summary>
    public bool IsOutside => Kind == EffectKind.SendEmail && (Target == FixedAddress || AddressField(Target) != null);

    /// <summary>The outcome every job can end with besides those it declares: it failed for good (CARD-3680).</summary>
    public const string JobFailed = "Failed";

    /// <summary>A Notify target that addresses the user who started the workflow, not a role (XSM-014).</summary>
    public const string Requester = "@requester";

    /// <summary>The user member a target <c>@Member</c> addresses (CARD-2615): the name after '@' for any target but
    /// <see cref="Requester"/> and <see cref="FixedAddress"/>; null for a role, those two or a bare '@'. A Task state's TaskRole, a Notify and a
    /// SendEmail target use it.</summary>
    public static string? UserMember(string? target) =>
        target is { Length: > 1 } && target[0] == '@' && target is not (Requester or FixedAddress) ? target[1..] : null;
}

public sealed record RuleParamDef(string Name, string Expression);

public sealed record RuleItemDef(string Name, string Expression, string TargetMember, string OutputExpression, int Order = 0);

public sealed record RuleSetDef(string Key, IReadOnlyList<RuleParamDef> Params, IReadOnlyList<RuleItemDef> Rules);

/// <summary>TaskRole: the role that decides a Task state, or a user member of the subject as <c>@Member</c> (the user it holds
/// when the task opens decides it; CARD-2615).</summary>
public sealed record StateDef(string Key, string Caption, StateKind Kind,
    string? TaskRole = null, int? WaitMinutes = null, IReadOnlyList<EffectDef>? OnEntry = null, IReadOnlyList<string>? Locked = null)
{
    public IReadOnlyList<EffectDef> Effects => OnEntry ?? [];
    /// <summary>Subject members that cannot change while an instance is in this state (the runtime's own SetFields excepted).</summary>
    public IReadOnlyList<string> LockedMembers => Locked ?? [];
}

public sealed record TransitionDef(string From, string Trigger, string To,
    string? Criteria = null, string? RequiredRole = null, int Order = 0);

public sealed record WorkflowDef(string Name, int Version, string InitialState,
    IReadOnlyList<StateDef> States, IReadOnlyList<TransitionDef> Transitions,
    IReadOnlyList<RuleSetDef>? RuleSets = null)
{
    public IReadOnlyList<RuleSetDef> RuleSetList => RuleSets ?? [];
    public RuleSetDef? RuleSet(string key) => RuleSetList.FirstOrDefault(r => r.Key == key);
    public StateDef State(string key) => States.First(s => s.Key == key);
    public IEnumerable<TransitionDef> From(string key) => Transitions.Where(t => t.From == key).OrderBy(t => t.Order);
}
