using DevExpress.EntityFrameworkCore.Security;
using DevExpress.ExpressApp;
using DevExpress.ExpressApp.EFCore;
using DevExpress.ExpressApp.Security;
using DevExpress.Persistent.Base;
using DevExpress.Persistent.BaseImpl.EF.PermissionPolicy;
using Microsoft.EntityFrameworkCore;
using XafStateless.Demo.Module.BusinessObjects;
using XafStateless.Engine;
using XafStateless.Module.BusinessObjects;
using XafStateless.Module.Controllers;
using XafStateless.Module.Services;

namespace XafStateless.Module.Tests;

/// <summary>CARD-3681: Start and Fire need Write on the subject. Write criteria that go through a reference the user may not
/// read are judged by the database, as the member criteria are (same helpers, so the same class).</summary>
public partial class NotificationRenderTests
{
    const string NeedsWrite = "changing the workflow of this PurchaseRequest requires write access to it";

    static void Write(PermissionPolicyRole r, string criteria, bool deny = false)
    {
        if (deny) r.AddTypePermission<PurchaseRequest>(SecurityOperations.Write, SecurityPermissionState.Allow);
        r.AddObjectPermission<PurchaseRequest>(SecurityOperations.Write, criteria, deny ? SecurityPermissionState.Deny : SecurityPermissionState.Allow);
    }

    /// <summary>A published two-step workflow without tasks.</summary>
    string Flow()
    {
        var def = new WorkflowDef($"wc-{Guid.NewGuid():N}", 1, "draft",
            [new("draft", "Draft", StateKind.Manual), new("done", "Done", StateKind.Final)], [new("draft", "Finish", "done")]);
        using var os = db.NewObjectSpace();
        var d = DefinitionMapper.ToDraft(os, def, typeof(PurchaseRequest).FullName!);
        os.CommitChanges();
        var r = new DefinitionService(new DefinitionStore()).Publish(os, d, "tester", WorkflowRoleCatalog.Names(os));
        Assert.True(r.Ok, string.Join("; ", r.Messages));
        return def.Name;
    }

    /// <summary>A saved request bought by <paramref name="buyerId"/>, started when <paramref name="flow"/> is given.</summary>
    Guid Request(Guid? buyerId, string? flow = null)
    {
        using var os = db.NewObjectSpace();
        var pr = os.CreateObject<PurchaseRequest>();
        (pr.Title, pr.Amount, pr.Buyer) = ("Desk", 12, buyerId is { } b ? os.GetObjectByKey<ApplicationUser>(b) : null);
        os.CommitChanges();
        if (flow != null)
        {
            var r = rt.Start(db.Caller("starter"), typeof(PurchaseRequest), pr.ID, flow);
            Assert.True(r.Ok, r.Message);
        }
        return pr.ID;
    }

    /// <summary>Start, Available and Fire for the user agree with <paramref name="may"/>, on requests of <paramref name="buyerId"/>.</summary>
    void Check(IObjectSpace user, SecurityStrategyComplex security, string flow, Guid? buyerId, bool may)
    {
        var c = new WorkflowCaller("user", _ => false, user, db.NewObjectSpace, security);
        var (fresh, running) = (Request(buyerId), Request(buyerId, flow));
        Assert.Equal(may ? ["Finish"] : [], rt.Available(c, typeof(PurchaseRequest), running).Select(t => t.Trigger));
        foreach (var r in new[] { rt.Start(c, typeof(PurchaseRequest), fresh, flow), rt.Fire(c, typeof(PurchaseRequest), running, "Finish") })
        {
            Assert.Equal(may, r.Ok);
            if (!may) Assert.Equal(NeedsWrite, r.Message);
        }
    }

    public static TheoryData<string, bool, bool, bool, bool> WriteMatrix()
    {
        var data = new TheoryData<string, bool, bool, bool, bool>();
        bool[] both = [false, true];
        foreach (var criteria in new[] { Mine, NotMine, NoBuyer })
            foreach (var deny in both) foreach (var users in both) foreach (var prefetch in both) foreach (var allMembers in both)
                data.Add(criteria, deny, users, prefetch, allMembers);
        return data;
    }

    [Theory, MemberData(nameof(WriteMatrix))]
    public void Write_criteria_decide_start_and_fire(string criteria, bool deny, bool users, bool prefetch, bool allMembers) => WithAllMembers(allMembers, () =>
    {
        var (name, me) = Reader(r =>
        {
            Write(r, criteria, deny);
            if (users) r.AddTypePermission<ApplicationUser>(SecurityOperations.Read, SecurityPermissionState.Allow);
        });
        using var provider = LogOn(name, out var security, prefetch);
        using var user = provider.CreateObjectSpace();
        var flow = Flow();
        foreach (var owner in new Guid?[] { me, someoneElse, null })
        {
            var holds = criteria switch { Mine => owner == me, NotMine => owner != me, _ => owner == null };
            Check(user, security, flow, owner, holds != deny);
        }
    });

    /// <summary>Roles add up: criteria in both, or one that grants the type.</summary>
    [Theory, InlineData(Mine, true, true, false), InlineData(null, true, true, true)]
    public void Two_roles_add_up(string? second, bool own, bool nobodys, bool others)
    {
        var (name, me) = Reader(r => Write(r, NoBuyer));
        AlsoIn(name, r =>
        {
            if (second != null) Write(r, second);
            else r.AddTypePermission<PurchaseRequest>(SecurityOperations.Write, SecurityPermissionState.Allow);
        });
        using var provider = LogOn(name, out var security);
        using var user = provider.CreateObjectSpace();
        var flow = Flow();
        Check(user, security, flow, me, own);
        Check(user, security, flow, null, nobodys);
        Check(user, security, flow, someoneElse, others);
    }

    public static TheoryData<string, bool> Grants() => new() { { "admin", true }, { "type", true }, { "read", false }, { "member", true }, { "my member", true }, { "not my member", false }, { "no-sql", false }, { "no-member", false }, { "sql-error", false }, { "blank", true }, { "several", false } };

    /// <summary>Grants that do not depend on the record answer as CanWrite does (Write on one member is
    /// enough, as before; its criteria count). Criteria without an SQL form refuse.</summary>
    [Theory, MemberData(nameof(Grants))]
    public void Other_grants(string kind, bool may)
    {
        var (name, me) = Reader(r =>
        {
            switch (kind)
            {
                case "admin": r.IsAdministrative = true; break;
                case "type": r.AddTypePermission<PurchaseRequest>(SecurityOperations.Write, SecurityPermissionState.Allow); break;
                case "member": r.AddMemberPermission<PurchaseRequest>(SecurityOperations.Write, "Title", null, SecurityPermissionState.Allow); break;
                case "my member": r.AddMemberPermission<PurchaseRequest>(SecurityOperations.Write, "Title", Mine, SecurityPermissionState.Allow); break;
                case "not my member": r.AddMemberPermission<PurchaseRequest>(SecurityOperations.Write, "Title", NotMine, SecurityPermissionState.Allow); break;
                case "no-sql": Write(r, "[Summary] <> 'x'"); break;   // calculated: true in memory
                case "sql-error": Write(r, "[Amount] / ([Amount] - 12) > 1"); break;   // the amount is 12
                case "several": Write(r, "[Amount] = 12; [Amount] = 999"); break;   // DevExpress refuses more than one
                case "blank": Write(r, " "); break;
                case "no-member": Write(r, "[NoSuchMember] = 1"); break;
            }
        });
        using var provider = LogOn(name, out var security);
        using var user = (EFCoreObjectSpace)provider.CreateObjectSpace();
        if (kind is "admin" or "type" or "read" or "member")
            Assert.Equal(may, security.CanWrite(user, user.GetObjectByKey<PurchaseRequest>(Request(me))));
        Check(user, security, Flow(), me, may);
    }

    /// <summary>The saved record is judged: an edit the user has not saved neither opens nor closes the workflow.</summary>
    [Theory, InlineData("[Amount] < 100", true), InlineData("[Amount] > 100", false)]
    public void An_unsaved_edit_does_not_count(string criteria, bool may)
    {
        var (name, me) = Reader(r => Write(r, criteria));
        var id = Request(me, Flow());
        using var provider = LogOn(name, out var security);
        using var user = provider.CreateObjectSpace();
        user.GetObjectByKey<PurchaseRequest>(id).Amount = 500;
        Assert.Equal(may, rt.Fire(new WorkflowCaller("user", _ => false, user, db.NewObjectSpace, security), typeof(PurchaseRequest), id, "Finish").Ok);
    }

    /// <summary>The Start button on a saved subject agrees with the runtime.</summary>
    [Theory, InlineData(Mine, true), InlineData(NotMine, false)]
    public void The_start_button_agrees_with_the_runtime(string criteria, bool start)
    {
        var (name, me) = Reader(r => Write(r, criteria));
        using var provider = LogOn(name, out var security);
        using var user = provider.CreateObjectSpace();
        Assert.Equal(start, SubjectWorkflowController.MayStart(user, security, user.GetObjectByKey<PurchaseRequest>(Request(me))));
    }

    /// <summary>The Start button on a new, unsaved subject: Write criteria cannot be judged yet and keep it, no Write hides it. The
    /// runtime's question (without orNew) stays a no.</summary>
    [Theory]
    [InlineData(NotMine, false, true), InlineData(NotMine, true, true), InlineData(null, false, false), InlineData(null, true, false)]
    public void A_new_subject_keeps_start(string? criteria, bool additional, bool start)
    {
        var (name, _) = Reader(r =>
        {
            foreach (var t in new[] { typeof(PurchaseRequest), typeof(OtherSubject) })
            {
                r.AddTypePermission(t, SecurityOperations.Read + ";" + SecurityOperations.Create, SecurityPermissionState.Allow);
                if (criteria != null) r.AddObjectPermission(t, SecurityOperations.Write, criteria, SecurityPermissionState.Allow);
            }
        }, subject: false);
        using var outerProvider = LogOn(name, out var security);
        using var innerProvider = new SecuredEFCoreObjectSpaceProvider<TestSubjectsDbContext>(security, XafTypesInfo.Instance, db.ConnectionString, (b, cs) => b.UseConnectionString(cs));
        using var outer = (EFCoreObjectSpace)outerProvider.CreateObjectSpace();
        using var inner = innerProvider.CreateObjectSpace();
        outer.AdditionalObjectSpaces.Add(inner);
        object subject = additional ? inner.CreateObject<OtherSubject>() : outer.CreateObject<PurchaseRequest>();
        Assert.Equal(start, SubjectWorkflowController.MayStart(outer, security, subject));
        Assert.False(new PermissionJudge(outer, security).MayWrite(subject));
    }

    /// <summary>A host's own check that denies more than the criteria say is still asked, wherever the host put it.</summary>
    [Theory, InlineData("server"), InlineData("client"), InlineData("strategy")]
    public void A_hosts_own_check_decides(string where)
    {
        var (name, me) = Reader(r =>
        {
            Write(r, "[Amount] < 100");
            r.AddMemberPermission<PurchaseRequest>(SecurityOperations.Read, "Amount", "[Amount] > 100", SecurityPermissionState.Deny);
        });
        var denies = false;
        using var provider = LogOn<DemoEFCoreDbContext>(name, out var security, create: where == "strategy" ? auth => new HostStrategy(auth, () => denies) : null);
        security.CustomizeRequestProcessors += (_, e) =>
        {
            if (where == "server")
                e.Processors[typeof(ServerPermissionRequest)] = new HostProcessor(PermissionsExtractor.GetPermissionsGroupedByRole(e.Permissions.GetPermissions<IOperationPermission>()), () => denies);
            if (where == "client")
                e.Processors[typeof(PermissionRequest)] = new HostWrapper(e.Processors[typeof(PermissionRequest)], () => denies);
        };
        var flow = Flow();
        foreach (var deny in new[] { false, true })
        {
            denies = deny;
            using var user = (EFCoreObjectSpace)provider.CreateObjectSpace();
            Check(user, security, flow, me, !deny);
            Assert.Equal(!deny, new PermissionJudge(user, security).MayRead(user.GetObjectByKey<PurchaseRequest>(Request(me)), "Amount"));
        }
    }

    static bool HostDenies(string operation, string? member) => operation == SecurityOperations.Write || member == "Amount";

    sealed class HostProcessor(IEnumerable<IEnumerable<IOperationPermission>> permissions, Func<bool> denies) : PermissionRequestProcessor(permissions)
    {
        protected override bool IsGrantedCore(ServerPermissionRequest request) => !(denies() && HostDenies(request.Operation, request.MemberName)) && base.IsGrantedCore(request);
    }

    sealed class HostWrapper(IPermissionRequestProcessor inner, Func<bool> denies) : IPermissionRequestProcessor
    {
        public bool IsGranted(IPermissionRequest request) => !(denies() && request is PermissionRequest p && HostDenies(p.Operation, p.MemberName)) && inner.IsGranted(request);
    }

    sealed class HostStrategy(AuthenticationBase auth, Func<bool> denies) : SecurityStrategyComplex(typeof(ApplicationUser), typeof(PermissionPolicyRole), auth)
    {
        public override bool IsGranted(IPermissionRequest request) => !(denies() && request is PermissionRequest p && HostDenies(p.Operation, p.MemberName)) && base.IsGranted(request);
    }

    /// <summary>A check made while the caller is still reading a query of the same space leaves the other records' unreadable
    /// members empty.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void A_check_inside_a_running_query_unmasks_nothing(bool prefetch)
    {
        var (name, me) = Reader(r =>
        {
            Write(r, Mine);
            r.AddMemberPermission<PurchaseRequest>(SecurityOperations.Read, "Amount", null, SecurityPermissionState.Deny);
        });
        for (var i = 0; i < 3; i++) Request(me);
        using var provider = LogOn(name, out var security, prefetch);
        using var user = (EFCoreObjectSpace)provider.CreateObjectSpace();
        var seen = new List<PurchaseRequest>();
        foreach (var p in user.GetObjectsQuery<PurchaseRequest>())
        {
            seen.Add(p);
            new PermissionJudge(user, security).MayWrite(p);
            Assert.All(seen, x => Assert.Equal(0, x.Amount));
        }
        Assert.True(seen.Count >= 3);
        Assert.All(seen, x => Assert.Equal(0, x.Amount));
    }

    /// <summary>A subject in a second DbContext is judged in the space that holds it.</summary>
    [Theory, InlineData(Mine, true), InlineData(NotMine, false)]
    public void Write_in_an_additional_object_space(string criteria, bool may)
    {
        var (name, me) = Reader(r =>
        {
            r.AddTypePermission<OtherSubject>(SecurityOperations.Read, SecurityPermissionState.Allow);
            r.AddObjectPermission<OtherSubject>(SecurityOperations.Write, criteria, SecurityPermissionState.Allow);
        });
        Guid id;
        using (var ctx = db.NewSubjectsContext())
        {
            var s = ctx.CreateProxy<OtherSubject>();
            (s.Name, s.BuyerId) = ("Desk", me);
            ctx.OtherSubjects.Add(s);
            ctx.SaveChanges();
            id = s.ID;
        }
        using var outerProvider = LogOn(name, out var security);
        using var innerProvider = new SecuredEFCoreObjectSpaceProvider<TestSubjectsDbContext>(security, XafTypesInfo.Instance, db.ConnectionString, (b, cs) => b.UseConnectionString(cs));
        using var outer = (EFCoreObjectSpace)outerProvider.CreateObjectSpace();
        using var inner = innerProvider.CreateObjectSpace();
        outer.AdditionalObjectSpaces.Add(inner);
        Assert.Equal(may, new PermissionJudge(outer, security).MayWrite(outer.GetObjectByKey<OtherSubject>(id)));
    }
}
