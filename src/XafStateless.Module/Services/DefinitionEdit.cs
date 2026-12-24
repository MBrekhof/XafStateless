using DevExpress.ExpressApp;
using XafStateless.Engine;
using XafStateless.Module.BusinessObjects;

namespace XafStateless.Module.Services;

/// <summary>The canvas's edits of a draft (CARD-3656), each on the entities in the view's object space and nothing committed:
/// Save, validation and <see cref="DefinitionGuard"/> work as for a form edit. Every operation refuses a definition that is not
/// a Draft. <see cref="Renamed"/> and <see cref="Deleted"/> also follow the forms' edits (<c>DefinitionReferenceController</c>).</summary>
public static class DefinitionEdit
{
    const int Limit = 100_000;   // a position from the browser: kept where the canvas can still show it

    public static WorkflowState AddState(IObjectSpace os, WorkflowDefinition d, int x, int y)
    {
        RequireDraft(d);
        KeepPositions(os, d);
        var keys = States(os, d).Select(s => s.Key).ToHashSet();
        var state = os.CreateObject<WorkflowState>();
        d.States.Add(state);   // before its values: the view validates on each change
        (state.Key, state.Caption, state.Kind) = (Unique("state", keys, "-"), "New state", StateKind.Manual);
        (state.CanvasX, state.CanvasY) = (Clamp(x), Clamp(y));
        if (string.IsNullOrEmpty(d.InitialStateKey)) d.InitialStateKey = state.Key;
        return state;
    }

    public static void Move(IObjectSpace os, WorkflowDefinition d, WorkflowState state, int x, int y)
    {
        RequireDraft(d);
        KeepPositions(os, d);
        (state.CanvasX, state.CanvasY) = (Clamp(x), Clamp(y));
    }

    /// <summary>A transition with an action name that is free on <paramref name="from"/> (a duplicate is a validation error), ranked last.
    /// From a Background state: the first outcome of its job that has no exit yet.</summary>
    public static WorkflowTransition Connect(IObjectSpace os, WorkflowDefinition d, WorkflowState from, WorkflowState to, WorkflowJobCatalog? jobs = null)
    {
        RequireDraft(d);
        var siblings = Transitions(os, d).Where(t => t.FromKey == from.Key).ToList();
        var transition = os.CreateObject<WorkflowTransition>();
        d.Transitions.Add(transition);   // before its values: the view validates on each change
        (transition.FromKey, transition.ToKey) = (from.Key, to.Key);
        var taken = Triggers(siblings);
        var outcomes = from.Kind == StateKind.Background
            ? jobs?.Outcomes(from.Effects.FirstOrDefault(e => e.Kind == EffectKind.StartJob && DefinitionMapper.Live(os, e))?.Target) : null;
        (transition.Trigger, transition.Order) = (outcomes?.FirstOrDefault(o => !taken.Contains(o)) ?? Unique("Next", taken, " "), siblings.Count == 0 ? 0 : siblings.Max(t => t.Order) + 1);
        return transition;
    }

    /// <summary>Moves the end of <paramref name="transition"/> to another state.</summary>
    public static void Reconnect(WorkflowDefinition d, WorkflowTransition transition, WorkflowState to)
    {
        RequireDraft(d);
        transition.ToKey = to.Key;
    }

    /// <summary>Deletes a state (with its transitions) or a transition.</summary>
    public static void Delete(IObjectSpace os, WorkflowDefinition d, object part)
    {
        RequireDraft(d);
        if (part is WorkflowState s)
        {
            Remove(os, d.States, s);
            Deleted(os, d, s);
        }
        else if (part is WorkflowTransition t) Remove(os, d.Transitions, t);
    }

    /// <summary>As XAF's own Delete on a nested list: out of the object space and out of the collection, which the list shows.</summary>
    static void Remove<T>(IObjectSpace os, IList<T> parts, T part) where T : class
    {
        os.Delete(part);
        parts.Remove(part);
    }

    public static void SetInitial(WorkflowDefinition d, WorkflowState state)
    {
        RequireDraft(d);
        d.InitialStateKey = state.Key;
    }

    /// <summary>After a state's key changed: its transitions and the initial state follow. Not when the new key is empty or
    /// either key belongs to another state: the references could then no longer be told apart (validation reports it).</summary>
    public static void Renamed(IObjectSpace os, WorkflowDefinition d, WorkflowState state, string? oldKey)
    {
        var newKey = state.Key;
        if (d.State != DefinitionState.Draft || string.IsNullOrWhiteSpace(oldKey) || string.IsNullOrWhiteSpace(newKey) || oldKey == newKey) return;
        if (States(os, d).Any(s => s != state && (s.Key == newKey || s.Key == oldKey))) return;
        foreach (var t in Transitions(os, d))
        {
            if (t.FromKey == oldKey) t.FromKey = newKey;
            if (t.ToKey == oldKey) t.ToKey = newKey;
        }
        if (d.InitialStateKey == oldKey) d.InitialStateKey = newKey;
    }

    /// <summary>After a state was deleted: its transitions go, and it is no longer the initial state. Not while another state
    /// has the same key: the transitions may be that one's.</summary>
    public static void Deleted(IObjectSpace os, WorkflowDefinition d, WorkflowState state)
    {
        if (d.State != DefinitionState.Draft || !DefinitionMapper.Live(os, d)) return;
        if (States(os, d).Any(s => s != state && s.Key == state.Key)) return;
        foreach (var t in Transitions(os, d).Where(t => t.FromKey == state.Key || t.ToKey == state.Key).ToList()) Remove(os, d.Transitions, t);
        if (d.InitialStateKey == state.Key) d.InitialStateKey = "";
    }

    public static IEnumerable<WorkflowState> States(IObjectSpace os, WorkflowDefinition d) => d.States.Where(s => DefinitionMapper.Live(os, s));

    public static IEnumerable<WorkflowTransition> Transitions(IObjectSpace os, WorkflowDefinition d) => d.Transitions.Where(t => DefinitionMapper.Live(os, t));

    /// <summary>Where each live state is drawn: as stored, else laid out; states without a position go below those that have one.</summary>
    public static Dictionary<WorkflowState, (int X, int Y)> Positions(IObjectSpace os, WorkflowDefinition d)
    {
        var states = States(os, d).ToList();
        var result = states.Where(s => s is { CanvasX: not null, CanvasY: not null }).ToDictionary(s => s, s => (s.CanvasX!.Value, s.CanvasY!.Value));
        if (result.Count == states.Count) return result;
        var top = result.Count == 0 ? 0 : result.Values.Max(p => p.Item2) + DefinitionLayout.RowHeight;
        foreach (var (state, (x, y)) in DefinitionLayout.Arrange(states, Transitions(os, d).ToList(), d.InitialStateKey, s => !result.ContainsKey(s)).ToList())
            result[state] = (x, top + y);
        return result;
    }

    /// <summary>Stores every state's drawn position, so that placing one does not move the others.</summary>
    static void KeepPositions(IObjectSpace os, WorkflowDefinition d)
    {
        foreach (var (state, (x, y)) in Positions(os, d))
            if (state.CanvasX != x || state.CanvasY != y) (state.CanvasX, state.CanvasY) = (x, y);
    }

    static void RequireDraft(WorkflowDefinition d)
    {
        if (d.State != DefinitionState.Draft) throw new UserFriendlyException($"'{d.Name}' v{d.Version} is {d.State}; only a draft can be edited.");
    }

    static HashSet<string> Triggers(IEnumerable<WorkflowTransition> transitions) => transitions.Select(t => t.Trigger ?? "").ToHashSet();

    static string Unique(string name, HashSet<string> taken, string separator)
    {
        if (!taken.Contains(name)) return name;
        for (var i = 2; ; i++) if (!taken.Contains($"{name}{separator}{i}")) return $"{name}{separator}{i}";
    }

    static int Clamp(int v) => Math.Clamp(v, -Limit, Limit);
}

/// <summary>Arranges states in columns, left to right: a state stands one column after the last state that leads to it, not
/// counting the transitions that lead back. States the initial one cannot reach start a block of their own below.</summary>
static class DefinitionLayout
{
    public const int ColumnWidth = 260, RowHeight = 120;

    public static Dictionary<WorkflowState, (int X, int Y)> Arrange(IReadOnlyList<WorkflowState> states, IReadOnlyList<WorkflowTransition> transitions,
        string? initialKey, Func<WorkflowState, bool> include)
    {
        var byKey = states.Where(s => !string.IsNullOrEmpty(s.Key)).GroupBy(s => s.Key).ToDictionary(g => g.Key, g => g.First());   // a draft may hold duplicates
        var next = states.ToDictionary(s => s, s => byKey.GetValueOrDefault(s.Key ?? "") != s ? [] : transitions.Where(t => t.FromKey == s.Key)
            .OrderBy(t => t.Order).Select(t => byKey.GetValueOrDefault(t.ToKey ?? "")).OfType<WorkflowState>().Distinct().ToList());

        var result = new Dictionary<WorkflowState, (int, int)>();
        var seen = new HashSet<WorkflowState>();
        var top = 0;
        foreach (var root in states.OrderBy(s => s.Key == initialKey ? 0 : 1))
        {
            if (seen.Contains(root)) continue;
            var (order, forward) = Walk(root, next, seen);
            var column = order.ToDictionary(s => s, _ => 0);
            foreach (var s in order) foreach (var to in forward[s]) column[to] = Math.Max(column[to], column[s] + 1);
            var rows = 0;
            foreach (var group in order.Where(include).GroupBy(s => column[s]))
            {
                var row = 0;
                foreach (var s in group) result[s] = (group.Key * ColumnWidth, top + row++ * RowHeight);
                rows = Math.Max(rows, row);
            }
            top += rows * RowHeight;
        }
        return result;
    }

    /// <summary>The unseen states reachable from <paramref name="root"/>, each before every state it leads to, and those forward steps.
    /// Iterative: the depth is the length of a user's workflow.</summary>
    static (List<WorkflowState> Order, Dictionary<WorkflowState, List<WorkflowState>> Forward) Walk(
        WorkflowState root, Dictionary<WorkflowState, List<WorkflowState>> next, HashSet<WorkflowState> seen)
    {
        var order = new List<WorkflowState>();
        var forward = new Dictionary<WorkflowState, List<WorkflowState>>();
        var open = new HashSet<WorkflowState>();   // on the path from the root: a step to one of these leads back
        var path = new Stack<(WorkflowState State, int Next)>([(root, 0)]);
        seen.Add(root); open.Add(root); forward[root] = [];
        while (path.TryPop(out var at))
        {
            if (at.Next == next[at.State].Count)
            {
                open.Remove(at.State);
                order.Add(at.State);
                continue;
            }
            path.Push((at.State, at.Next + 1));
            var to = next[at.State][at.Next];
            if (open.Contains(to)) continue;
            if (seen.Add(to)) { open.Add(to); forward[to] = []; path.Push((to, 0)); }
            else if (!forward.ContainsKey(to)) continue;   // in an earlier block
            forward[at.State].Add(to);
        }
        order.Reverse();
        return (order, forward);
    }
}
