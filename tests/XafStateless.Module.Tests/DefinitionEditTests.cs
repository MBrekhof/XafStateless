using DevExpress.ExpressApp;
using XafStateless.Demo.Module.BusinessObjects;
using XafStateless.Engine;
using XafStateless.Module.BusinessObjects;
using XafStateless.Module.Services;

namespace XafStateless.Module.Tests;

/// <summary>The canvas's edits (CARD-3656): on the entities, uncommitted, on a Draft only.</summary>
public class DefinitionEditTests : IClassFixture<TestDb>
{
    readonly TestDb db;
    public DefinitionEditTests(TestDb db) => this.db = db;

    /// <summary>draft -> review -> ordered | rejected, review -> draft (leads back); saved, no positions.</summary>
    static WorkflowDefinition Draft(IObjectSpace os)
    {
        var d = DefinitionMapper.ToDraft(os, new($"edit-{Guid.NewGuid():N}", 1, "draft",
            [new("draft", "Draft", StateKind.Manual), new("review", "Review", StateKind.Manual), new("ordered", "Ordered", StateKind.Final), new("rejected", "Rejected", StateKind.Final)],
            [new("draft", "submit", "review"), new("review", "approve", "ordered"), new("review", "reject", "rejected", Order: 1), new("review", "back", "draft", Order: 2)]),
            typeof(PurchaseRequest).FullName!);
        os.CommitChanges();
        return d;
    }

    static WorkflowState State(WorkflowDefinition d, string key) => d.States.Single(s => s.Key == key);
    static string[] Edges(IObjectSpace os, WorkflowDefinition d) =>
        DefinitionEdit.Transitions(os, d).Select(t => $"{t.FromKey}-{t.Trigger}-{t.ToKey}").Order(StringComparer.Ordinal).ToArray();

    [Fact] public void A_definition_without_positions_is_laid_out_in_columns()
    {
        using var os = db.NewObjectSpace();
        var d = Draft(os);
        var lost = DefinitionEdit.States(os, d).Single(s => s.Key == "rejected");
        var at = DefinitionEdit.Positions(os, d).ToDictionary(p => p.Key.Key, p => p.Value);
        Assert.Equal(0, at["draft"].X);
        Assert.True(at["draft"].X < at["review"].X && at["review"].X < at["ordered"].X);
        Assert.Equal(at["ordered"].X, at["rejected"].X);
        Assert.Equal(4, at.Values.Distinct().Count());
        Assert.False(os.IsModified);   // looking stores nothing
        // A longer way round pushes a state behind the last one that leads to it.
        DefinitionEdit.Connect(os, d, State(d, "ordered"), lost);
        at = DefinitionEdit.Positions(os, d).ToDictionary(p => p.Key.Key, p => p.Value);
        Assert.True(at["ordered"].X < at["rejected"].X);
    }

    [Fact] public void Layout_survives_duplicate_keys_unknown_keys_and_unreachable_states()
    {
        using var os = db.NewObjectSpace();
        var d = Draft(os);
        State(d, "ordered").Key = "rejected";
        d.Transitions.First().ToKey = "nowhere";
        d.InitialStateKey = "";
        var at = DefinitionEdit.Positions(os, d);
        Assert.Equal(4, at.Count);
        Assert.Equal(4, at.Values.Distinct().Count());
    }

    [Fact] public void Moving_one_state_keeps_the_others_where_they_were_drawn()
    {
        using var os = db.NewObjectSpace();
        var d = Draft(os);
        var before = DefinitionEdit.Positions(os, d);
        DefinitionEdit.Move(os, d, State(d, "review"), 33, int.MaxValue);
        os.CommitChanges();
        var after = DefinitionEdit.Positions(os, d);
        Assert.Equal((33, 100_000), after[State(d, "review")]);
        foreach (var key in new[] { "draft", "ordered", "rejected" }) Assert.Equal(before[State(d, key)], after[State(d, key)]);

        // A state added in a form has no position: below the others, which stay.
        var added = os.CreateObject<WorkflowState>();
        (added.Key, added.Caption) = ("late", "Late");
        d.States.Add(added);
        var third = DefinitionEdit.Positions(os, d);
        Assert.True(third[added].Y > 100_000);
        Assert.Equal(after[State(d, "draft")], third[State(d, "draft")]);
    }

    [Fact] public void Added_states_get_free_keys_and_the_first_one_becomes_initial()
    {
        using var os = db.NewObjectSpace();
        var d = os.CreateObject<WorkflowDefinition>();
        var one = DefinitionEdit.AddState(os, d, 10, 20);
        var two = DefinitionEdit.AddState(os, d, 300, 20);
        Assert.Equal(("state", "state-2", "state"), (one.Key, two.Key, d.InitialStateKey));
        Assert.Equal((10, 20), DefinitionEdit.Positions(os, d)[one]);
    }

    [Fact] public void Connections_get_a_free_action_name_and_rank_last()
    {
        using var os = db.NewObjectSpace();
        var d = Draft(os);
        var (review, ordered) = (State(d, "review"), State(d, "ordered"));
        var first = DefinitionEdit.Connect(os, d, review, ordered);
        var second = DefinitionEdit.Connect(os, d, review, review);
        Assert.Equal(("review", "Next", "ordered", 3), (first.FromKey, first.Trigger, first.ToKey, first.Order));
        Assert.Equal(("review", "Next 2", "review", 4), (second.FromKey, second.Trigger, second.ToKey, second.Order));
        DefinitionEdit.Reconnect(d, first, State(d, "draft"));
        Assert.Equal("draft", first.ToKey);
    }

    /// <summary>The view validates on ObjectChanged (<c>DefinitionController</c>): the last one must see the finished edit, or
    /// Publish stays disabled with a problem that is solved already.</summary>
    [Fact] public void The_last_change_event_sees_the_finished_edit()
    {
        using var os = db.NewObjectSpace();
        var d = Draft(os);
        var svc = new DefinitionService(new DefinitionStore());
        IReadOnlyList<string> Now() => svc.Validate(os, d, []).Messages;
        IReadOnlyList<string>? seen = null;
        os.ObjectChanged += (_, _) => seen = Now();
        var added = DefinitionEdit.AddState(os, d, 0, 0);
        Assert.NotEmpty(Now());   // no way in or out yet
        Assert.Equal(Now(), seen);
        DefinitionEdit.Connect(os, d, State(d, "review"), added);
        Assert.Equal(Now(), seen);
        DefinitionEdit.Connect(os, d, added, State(d, "ordered"));
        Assert.Equal([], Now());
        Assert.Equal(Now(), seen);
    }

    [Fact] public void Deleting_a_state_takes_its_transitions_and_the_initial_state_with_it()
    {
        using var os = db.NewObjectSpace();
        var d = Draft(os);
        DefinitionEdit.Delete(os, d, State(d, "draft"));
        Assert.Equal("", d.InitialStateKey);
        Assert.Equal(["review-approve-ordered", "review-reject-rejected"], Edges(os, d));
        Assert.Equal((3, 2), (d.States.Count, d.Transitions.Count));   // the lists on screen show the collections
        DefinitionEdit.Delete(os, d, d.Transitions.Single(t => t.Trigger == "reject"));
        os.CommitChanges();
        using var fresh = db.NewObjectSpace();
        Assert.Equal(["review-approve-ordered"], Edges(fresh, fresh.GetObject(d)));
        Assert.Equal(3, DefinitionEdit.States(fresh, fresh.GetObject(d)).Count());
    }

    [Fact] public void A_renamed_key_takes_its_references_along_unless_they_become_ambiguous()
    {
        using var os = db.NewObjectSpace();
        var d = Draft(os);
        var draft = State(d, "draft");
        void Rename(string to) { var old = draft.Key; draft.Key = to; DefinitionEdit.Renamed(os, d, draft, old); }

        Rename("start");
        Assert.Equal("start", d.InitialStateKey);
        Assert.Contains("start-submit-review", Edges(os, d));
        Assert.Contains("review-back-start", Edges(os, d));

        Rename("review");   // another state's key: nothing moves, and correcting it does not drag review's transitions along
        Rename("begin");
        Assert.Contains("review-approve-ordered", Edges(os, d));
        Assert.Contains("start-submit-review", Edges(os, d));
        draft.Key = "start";
        Rename("");
        Assert.Contains("start-submit-review", Edges(os, d));
    }

    [Fact] public void Deleting_one_of_two_states_with_the_same_key_leaves_the_transitions()
    {
        using var os = db.NewObjectSpace();
        var d = Draft(os);
        var copy = DefinitionEdit.AddState(os, d, 0, 0);
        copy.Key = "review";
        DefinitionEdit.Delete(os, d, copy);
        Assert.Equal(4, Edges(os, d).Length);
    }

    [Fact] public void A_published_definition_is_refused_and_a_new_version_keeps_the_positions()
    {
        var svc = new DefinitionService(new DefinitionStore());
        Guid id;
        string name;
        using (var os = db.NewObjectSpace())
        {
            var d = Draft(os);
            DefinitionEdit.Move(os, d, State(d, "review"), 70, 80);
            os.CommitChanges();
            Assert.True(svc.Publish(os, d, "me", []) is { Ok: true } r, string.Join("; ", svc.Validate(os, d, []).Messages));
            (id, name) = (d.ID, d.Name);
            var (review, edge) = (State(d, "review"), d.Transitions.First());
            foreach (var refused in new Action[]
                     {
                         () => DefinitionEdit.AddState(os, d, 0, 0), () => DefinitionEdit.Move(os, d, review, 1, 1), () => DefinitionEdit.Connect(os, d, review, review),
                         () => DefinitionEdit.Reconnect(d, edge, review), () => DefinitionEdit.Delete(os, d, review), () => DefinitionEdit.SetInitial(d, review),
                     })
                Assert.Contains("only a draft", Assert.Throws<UserFriendlyException>(refused).Message);
            Assert.False(os.IsModified);
        }
        using (var os = db.NewObjectSpace())   // past the operations: the guard refuses a position like any other column
        {
            State(os.GetObjectByKey<WorkflowDefinition>(id), "review").CanvasX = 5;
            Assert.StartsWith("Workflow definition:", Assert.Throws<UserFriendlyException>(os.CommitChanges).Message);
        }
        using (var os = db.NewObjectSpace())
        {
            var next = svc.NewDraft(os, name);
            Assert.Equal((70, 80), DefinitionEdit.Positions(os, next)[State(next, "review")]);
        }
    }
}
