using XafStateless.Engine;
namespace XafStateless.Engine.Tests;

/// <summary>The rules for a Background state and Start job (CARD-3680).</summary>
public class BackgroundStateTests
{
    sealed class JobEnv : IWorkflowEnvironment
    {
        public bool RoleExists(string r) => r == "Approvers";
        public string? CheckCriteria(string c) => null;
        public string? CheckEffect(EffectDef e) => e.Kind == EffectKind.StartJob && JobOutcomes(e.Target) == null ? $"job '{e.Target}' is not registered" : null;
        public string? CheckMember(string m) => null;
        public string? CheckUserMember(string m) => m == "Buyer" ? null : "not a user";
        public IReadOnlyList<string>? JobOutcomes(string job) => job == "import" ? ["Done", "Rejected", EffectDef.JobFailed] : null;
    }

    static readonly EffectDef Import = new(EffectKind.StartJob, "import", "");
    static IReadOnlyList<string> V(WorkflowDef d) => WorkflowValidator.Validate(d, new JobEnv());

    static WorkflowDef Def(StateDef? importing = null, params TransitionDef[] exits) => new("import", 1, "importing",
        [importing ?? new("importing", "Importing", StateKind.Background, OnEntry: [Import]), new("check", "Check", StateKind.Manual), new("end", "End", StateKind.Final)],
        [.. exits.Length > 0 ? exits : [new("importing", "Done", "check"), new("importing", "Rejected", "end"), new("importing", "Failed", "end")], new("check", "Close", "end")]);

    [Fact] public void Exits_named_after_the_outcomes_are_valid() => Assert.Empty(V(Def()));

    [Fact] public void Every_outcome_needs_an_exit_and_every_exit_an_outcome()
    {
        var errs = V(Def(null, new("importing", "Done", "check"), new("importing", "Cancel", "end"), new("importing", "Failed", "end")));
        Assert.Equal(2, errs.Count);
        Assert.Contains(errs, e => e.Contains("no exit for the outcome 'Rejected'") && e.Contains("Done, Rejected, Failed"));
        Assert.Contains(errs, e => e.Contains("exit 'Cancel' is not an outcome"));
    }

    [Theory, InlineData("Amount > 1", null), InlineData(null, "Approvers")]
    public void An_exit_has_no_condition(string? criteria, string? role) =>
        Assert.Contains("exit 'Done' cannot have criteria or a role", Assert.Single(V(Def(null, new("importing", "Done", "check", criteria, role),
            new("importing", "Rejected", "end"), new("importing", "Failed", "end")))));

    [Fact] public void Exactly_one_job()
    {
        Assert.Contains(V(Def(new("importing", "Importing", StateKind.Background))), e => e.Contains("exactly one Start job"));
        Assert.Contains(V(Def(new("importing", "Importing", StateKind.Background, OnEntry: [Import, Import]))), e => e.Contains("exactly one Start job"));
        Assert.Equal(["effect on 'importing': job 'nope' is not registered"],
            V(Def(new("importing", "Importing", StateKind.Background, OnEntry: [new(EffectKind.StartJob, "nope", "")]))));
    }

    [Fact] public void A_forgotten_kind_is_noticed()
    {
        var errs = V(Def(new("importing", "Importing", StateKind.Manual, OnEntry: [Import])));
        Assert.Equal(3, errs.Count);
        Assert.All(errs, e => Assert.Contains("set the Kind to Background", e));
        Assert.Empty(V(Def(new("importing", "Importing", StateKind.Manual, OnEntry: [Import]), new TransitionDef("importing", "Next", "check"))));
    }

    [Theory, InlineData("Approvers", null), InlineData("@requester", null), InlineData("@Buyer", null), InlineData("[Email]", null), InlineData("@fixed", null),
     InlineData("Nobody", "role 'Nobody' does not exist"), InlineData("[]", "role '[]' does not exist")]
    public void Send_email_takes_a_role_a_user_or_an_address(string target, string? error)
    {
        var mail = new EffectDef(EffectKind.SendEmail, target, "text") { MailSubject = "subject" };
        var errs = V(Def(new("importing", "Importing", StateKind.Background, OnEntry: [Import, mail])));   // beside the job: nothing waits for it
        Assert.Equal(error is null ? [] : [error], errs);
        Assert.Equal(target is "[Email]" or "@fixed", mail.IsOutside);
    }

    [Fact] public void Work_does_not_repeat_without_a_pause()
    {
        Assert.Contains(V(Def(null, new("importing", "Done", "check"), new("importing", "Rejected", "end"), new("importing", "Failed", "importing"))),
            e => e.Contains("cannot transition to itself"));

        WorkflowDef Loop(StateDef between, params TransitionDef[] exits) => Def() with
        {
            States = [.. Def().States, between],
            Transitions = [new("importing", "Done", "check"), new("importing", "Rejected", "end"), new("importing", "Failed", "again"), new("check", "Close", "end"), .. exits],
        };
        Assert.Contains("without a pause", Assert.Single(V(Loop(new("again", "Again", StateKind.Decision),
            new("again", "Yes", "importing", "Amount > 1"), new("again", "No", "end", Order: 1)))));
        Assert.Empty(V(Loop(new("again", "Again", StateKind.Wait, WaitMinutes: 10), new TransitionDef("again", "Waited", "importing"))));
    }

    [Fact] public void The_diagram_shows_the_kind_and_the_job()
    {
        Assert.All(Enum.GetValues<StateKind>(), k => Assert.NotEmpty(WorkflowMermaid.StyleOf(k)));
        Assert.Contains("Importing<br/>job import", WorkflowMermaid.Format(Def(), new(Details: true)));
    }
}
