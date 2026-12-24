using DevExpress.Data.Filtering;
using DevExpress.EntityFrameworkCore.Security;
using DevExpress.ExpressApp;
using DevExpress.ExpressApp.EFCore;
using DevExpress.ExpressApp.Security;
using DevExpress.Persistent.Base;
using DevExpress.Persistent.BaseImpl.EF.PermissionPolicy;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using XafStateless.Demo.Module.BusinessObjects;
using XafStateless.Engine;
using XafStateless.Module.BusinessObjects;
using XafStateless.Module.Services;

namespace XafStateless.Module.Tests;

/// <summary>CARD-3673: member permissions whose criteria go through a reference the reader may not read. DevExpress judges
/// those in memory, on a record where that reference is empty; <c>PermissionJudge</c> lets the database judge them.</summary>
[Xunit.Collection(ReferenceModeCollection.Name)]
public partial class NotificationRenderTests
{
    const string Mine = "[Buyer.ID] = CurrentUserId()";
    const string NotMine = "Not([Buyer.ID] = CurrentUserId())";
    const string NoBuyer = "[Buyer] Is Null";
    const string NoSuchRole = "[Buyer.Roles][[Name] = 'no-such'].Count() = 0";   // holds for everyone, and without a buyer

    /// <summary>A new role with its user, both named as the result; reads WorkflowInstance, plus <paramref name="grant"/>.</summary>
    (string Name, Guid Id) Reader(Action<PermissionPolicyRole> grant, bool subject = true)
    {
        var name = $"mc-{Guid.NewGuid():N}";
        using (var os = db.NewObjectSpace())
            Role(os, name, r =>
            {
                r.AddTypePermission<WorkflowInstance>(SecurityOperations.Read, SecurityPermissionState.Allow);
                grant(r);
            }, subject: subject);
        using var check = db.NewObjectSpace();
        return (name, check.FirstOrDefault<ApplicationUser>(u => u.UserName == name)!.ID);
    }

    /// <summary>The user <paramref name="name"/> gets one more role.</summary>
    void AlsoIn(string name, Action<PermissionPolicyRole> grant)
    {
        using var os = db.NewObjectSpace();
        var role = os.CreateObject<PermissionPolicyRole>();
        role.Name = $"{name}-2";
        grant(role);
        os.FirstOrDefault<ApplicationUser>(u => u.UserName == name)!.Roles.Add(role);
        os.CommitChanges();
    }

    /// <summary>Runs <paramref name="test"/> with the demo's reference mode. The setting is static and changes what every role
    /// may read, so this class runs alone (<see cref="ReferenceModeCollection"/>).</summary>
    static void WithAllMembers(bool on, Action test)
    {
        var was = SecurityStrategy.AutoAssociationReferencePropertyMode;
        if (on) SecurityStrategy.AutoAssociationReferencePropertyMode = ReferenceWithoutAssociationPermissionsMode.AllMembers;
        try { test(); }
        finally { SecurityStrategy.AutoAssociationReferencePropertyMode = was; }
    }

    /// <summary>Runs <paramref name="sql"/> for a note outside EF; {Type} stands for that type's table.</summary>
    void Sql(Guid noteId, string sql, params (string Name, object Value)[] values)
    {
        using var ctx = db.NewDbContext();
        foreach (var t in new[] { typeof(WorkflowInstance), typeof(WorkflowNotification) })
            sql = sql.Replace($"{{{t.Name}}}", $"[{ctx.Model.FindEntityType(t)!.GetTableName()}]");
        using var conn = new SqlConnection(db.ConnectionString);
        conn.Open();
        using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@id", noteId);
        foreach (var (name, value) in values) cmd.Parameters.AddWithValue(name, value);
        Assert.Equal(1, cmd.ExecuteNonQuery());
    }

    public static TheoryData<string, bool, bool, bool, bool> Matrix()
    {
        var data = new TheoryData<string, bool, bool, bool, bool>();
        bool[] both = [false, true];
        foreach (var criteria in new[] { Mine, NotMine, NoBuyer, NoSuchRole })
            foreach (var deny in both) foreach (var users in both) foreach (var prefetch in both) foreach (var allMembers in both)
                data.Add(criteria, deny, users, prefetch, allMembers);
        return data;
    }

    /// <summary>The leak and its reverse, for a plain member, a reference and a path over it: shown exactly when the criteria
    /// say so, for a request bought by the reader, by someone else and by nobody. A calculated member never shows a denied
    /// amount.</summary>
    [Theory, MemberData(nameof(Matrix))]
    public void Member_criteria_are_judged_on_the_real_record(string criteria, bool deny, bool users, bool prefetch, bool allMembers) => WithAllMembers(allMembers, () =>
    {
        var (name, me) = Reader(r =>
        {
            if (users)
            {
                r.AddTypePermission<ApplicationUser>(SecurityOperations.Read, SecurityPermissionState.Allow);
                r.AddTypePermission<PermissionPolicyRole>(SecurityOperations.Read, SecurityPermissionState.Allow);
            }
            if (deny) r.AddTypePermission<PurchaseRequest>(SecurityOperations.Read, SecurityPermissionState.Allow);
            else r.AddMemberPermission<PurchaseRequest>(SecurityOperations.Read, "Title;Buyer;Summary", null, SecurityPermissionState.Allow);
            r.AddMemberPermission<PurchaseRequest>(SecurityOperations.Read, "Amount;Workflow", criteria, deny ? SecurityPermissionState.Deny : SecurityPermissionState.Allow);
        }, subject: false);
        const string template = "A={Amount} W={Workflow.StateKey} R={Workflow} S={Summary}";
        foreach (var (who, note) in new[] { ("me", Notified(template, buyerId: me)), ("other", Notified(template)), ("nobody", Notified(template, noBuyer: true)) })
        {
            var holds = criteria switch { Mine => who == "me", NotMine => who != "me", NoBuyer => who == "nobody", _ => true };
            var text = RenderFor(note, name, prefetch);
            var full = Unsecured(note);
            Assert.Contains("A=12.00 W=draft R=", full);
            if (deny != holds) Assert.StartsWith(full[..full.IndexOf(" S=")], text);
            else
            {
                Assert.StartsWith($"A={M} W={M} R={M} S=", text);
                Assert.DoesNotContain("12.00", text);
            }
        }
    });

    /// <summary>The criteria sit on the record a path walks to, and go through its own unreadable reference.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void Criteria_on_the_referenced_record_are_judged_too(bool prefetch)
    {
        const string template = "S={Workflow.StateKey} T={Title}";
        var note = Notified(template);
        var (denied, _) = Reader(r => r.AddMemberPermission<WorkflowInstance>(SecurityOperations.Read, "StateKey", "[Definition.Version] = 1", SecurityPermissionState.Deny));
        var (allowed, _) = Reader(r => r.AddMemberPermission<WorkflowInstance>(SecurityOperations.Read, "StateKey", "[Definition.Version] = 2", SecurityPermissionState.Deny));
        Assert.Equal($"S={M} T=Desk", RenderFor(note, denied, prefetch));
        Assert.Equal("S=draft T=Desk", RenderFor(note, allowed, prefetch));
    }

    [Theory, InlineData(false), InlineData(true)]
    public void A_second_role_that_grants_the_member_shows_it(bool allMembers) => WithAllMembers(allMembers, () =>
    {
        var (name, me) = Reader(r => r.AddMemberPermission<PurchaseRequest>(SecurityOperations.Read, "Amount", Mine, SecurityPermissionState.Deny));
        var note = Notified("A={Amount}", buyerId: me);
        Assert.Equal($"A={M}", RenderFor(note, name));
        AlsoIn(name, r => r.AddTypePermission<PurchaseRequest>(SecurityOperations.Read, SecurityPermissionState.Allow));
        Assert.Equal("A=12.00", RenderFor(note, name));
    });

    /// <summary>Plan review B1: with the reference mode on, one role may read a user a readable request refers to (nothing
    /// refers to this one any more), the other denies the name. Judged role by role neither gives the right, but DevExpress
    /// adds the roles up and shows the name in the application: the notice shows what the application shows.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public void Two_roles_add_up_as_they_do_in_the_application(bool byCriteria) => WithAllMembers(true, () =>
    {
        Guid gone;
        var userName = $"was-buyer-{Guid.NewGuid():N}";
        using (var os = db.NewObjectSpace())
        {
            var u = os.CreateObject<ApplicationUser>();
            (u.UserName, u.IsActive) = (userName, true);
            os.CommitChanges();
            gone = u.ID;
        }
        var (name, _) = Reader(_ => { });
        AlsoIn(name, r =>
        {
            if (byCriteria) r.AddObjectPermission<ApplicationUser>(SecurityOperations.Read, $"[UserName] = '{userName}'", SecurityPermissionState.Allow);
            else r.AddTypePermission<ApplicationUser>(SecurityOperations.Read, SecurityPermissionState.Allow);
            r.AddMemberPermission<ApplicationUser>(SecurityOperations.Read, nameof(ApplicationUser.UserName), null, SecurityPermissionState.Deny);
        });
        var note = Notified("U={Buyer.UserName}", buyerId: gone);
        Change(note, pr => { Assert.NotNull(pr.Buyer); pr.Buyer = null; });
        using var provider = LogOn(name, out _);
        using var secured = provider.CreateObjectSpace();
        Assert.Equal(userName, secured.GetObjectByKey<ApplicationUser>(gone).UserName);
        Assert.Equal($"U={userName}", RenderFor(note, name));
    });

    /// <summary>Plan review B2: a member renamed since the snapshot. DevExpress has no criteria for it, which is no grant; the
    /// role's criteria on the type must not make it one.</summary>
    [Fact] public void A_member_that_no_longer_exists_masks()
    {
        var (name, _) = Reader(r => r.AddObjectPermission<PurchaseRequest>(SecurityOperations.Read, "[Title] = 'Desk'", SecurityPermissionState.Allow), subject: false);
        var note = Notified("T={Title}");
        Assert.Equal("T=Desk", RenderFor(note, name));
        Guid subject;
        using (var os = db.NewObjectSpace()) subject = os.GetObjectByKey<WorkflowNotification>(note).Instance!.SubjectId;
        SetSnapshot(note, $$"""{"Title":{"Text":"old","Reads":[{"Type":"{{typeof(PurchaseRequest).FullName}}","Key":"{{subject}}","Member":"Renamed"}] } }""");
        Assert.Equal($"T={M}", RenderFor(note, name));
    }

    /// <summary>Plan review B3: a denied value that is 0 gives itself away as well.</summary>
    [Fact] public void A_calculated_member_does_not_show_a_denied_default_value()
    {
        var (name, me) = Reader(r => r.AddMemberPermission<PurchaseRequest>(SecurityOperations.Read, "Amount", Mine, SecurityPermissionState.Deny));
        var note = Notified("S={Summary}", buyerId: me);
        Assert.Equal($"S={M}", RenderFor(note, name));
        Change(note, pr => pr.Amount = 0);
        Assert.Equal($"S={M}", RenderFor(note, name));
    }

    /// <summary>Plan review S1: such a role has no right to the key and the other members; those are blanked or say nothing.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void A_role_with_only_member_grants_sees_a_calculated_member(bool prefetch)
    {
        var (name, _) = Reader(r => r.AddMemberPermission<PurchaseRequest>(SecurityOperations.Read, "Title;Amount;Summary", null, SecurityPermissionState.Allow), subject: false);
        Assert.Equal("S=Desk (12.00)", RenderFor(Notified("S={Summary}"), name, prefetch));
    }

    /// <summary>Plan review S2: criteria over an unmapped member have no SQL form. That read masks; the rest still renders.</summary>
    [Theory, InlineData("[Summary] = 'x'"), InlineData("[Summary] <> 'x'")]
    public void Criteria_the_database_cannot_judge_mask(string criteria)
    {
        var (name, _) = Reader(r => r.AddMemberPermission<PurchaseRequest>(SecurityOperations.Read, "Amount", criteria, SecurityPermissionState.Deny));
        Assert.Equal($"T=Desk A={M}", RenderFor(Notified("T={Title} A={Amount}"), name));
    }

    /// <summary>The check switches the context's security off for its own query only, also when that query fails.</summary>
    [Theory, InlineData(Mine), InlineData("[Summary] = 'x'")]
    public void The_space_is_secured_again_after_a_render(string criteria)
    {
        var (name, me) = Reader(r =>
        {
            r.AddObjectPermission<PurchaseRequest>(SecurityOperations.Read, "[Title] = 'Lamp'", SecurityPermissionState.Deny);
            r.AddMemberPermission<PurchaseRequest>(SecurityOperations.Read, "Amount", criteria, SecurityPermissionState.Deny);
        });
        var (note, hidden) = (Notified("A={Amount}", buyerId: me), Notified());
        Change(hidden, pr => pr.Title = "Lamp");
        using var provider = LogOn(name, out var security);
        using var secured = provider.CreateObjectSpace();
        using var outbox = db.NewObjectSpace();
        Assert.Equal($"A={M}", WorkflowNotifications.Render(outbox.GetObjectByKey<WorkflowNotification>(note), secured, security));
        Assert.Null(secured.GetObjectByKey<PurchaseRequest>(outbox.GetObjectByKey<WorkflowNotification>(hidden).Instance!.SubjectId));
        Assert.Empty(secured.GetObjects<PurchaseRequest>(CriteriaOperator.Parse("[Title] = 'Lamp'")));
    }

    [Theory, InlineData(false), InlineData(true)]
    public void A_row_without_snapshot_masks_a_member_denied_by_criteria(bool prefetch)
    {
        var (name, me) = Reader(r => r.AddMemberPermission<PurchaseRequest>(SecurityOperations.Read, "Amount", Mine, SecurityPermissionState.Deny));
        var (mine, theirs) = (Notified("A={Amount}", buyerId: me), Notified("A={Amount}"));
        SetSnapshot(mine, null);
        SetSnapshot(theirs, null);
        Assert.Equal($"A={M}", RenderFor(mine, name, prefetch));
        Assert.Equal("A=12.00", RenderFor(theirs, name, prefetch));
    }

    /// <summary>Review round 2, F2: the database says the reader may see the amount, but DevExpress blanked it in their space,
    /// so a text made there would show 0 as if it were real. With prefetch DevExpress judges this one right.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void A_wrongly_blanked_value_masks_instead_of_showing_zero(bool prefetch)
    {
        var (name, me) = Reader(r =>
        {
            r.AddMemberPermission<PurchaseRequest>(SecurityOperations.Read, "Title;Buyer;Summary", null, SecurityPermissionState.Allow);
            r.AddMemberPermission<PurchaseRequest>(SecurityOperations.Read, "Amount", Mine, SecurityPermissionState.Allow);
        }, subject: false);
        var note = Notified("A={Amount} S={Summary}", buyerId: me);
        var summary = prefetch ? "Desk (12.00)" : M;
        Assert.Equal($"A=12.00 S={summary}", RenderFor(note, name, prefetch));   // the snapshot holds the amount
        SetSnapshot(note, null);
        Assert.Equal($"A={(prefetch ? "12.00" : M)} S={summary}", RenderFor(note, name, prefetch));
    }

    /// <summary>Review round 2, F1: a stored list of values and a collection of records can hold what the reader may not see as
    /// well; a calculated member over them must not show it.</summary>
    [Theory]
    [InlineData("Tags", Mine, "secret", 1, false)]     // left there, though denied
    [InlineData("Tags", NotMine, "", 1, false)]        // blanked, though readable
    [InlineData("Tags", null, "", 1, true)]
    [InlineData("Lines", null, "secret", 0, true)]     // DevExpress empties a denied collection
    [InlineData("Lines", Mine, "secret", 0, true)]     // by criteria too: those the database judges
    [InlineData("BuyerId", null, "secret", 1, false)]  // a foreign key is never blanked
    [InlineData("Name", null, "secret", 1, true)]
    public void Lists_and_foreign_keys_count_for_a_calculated_member(string member, string? criteria, string tags, int lines, bool shows)
    {
        var (name, me) = Reader(r =>
        {
            r.AddTypePermission<OtherSubject>(SecurityOperations.Read, SecurityPermissionState.Allow);
            r.AddTypePermission<OtherLine>(SecurityOperations.Read, SecurityPermissionState.Allow);
            r.AddMemberPermission<OtherSubject>(SecurityOperations.Read, member, criteria, SecurityPermissionState.Deny);
        });
        Guid id;
        using (var ctx = db.NewSubjectsContext())
        {
            var s = ctx.CreateProxy<OtherSubject>();
            (s.Name, s.BuyerId) = ("Desk", me);
            s.Tags.Add("secret");
            ctx.OtherSubjects.Add(s);
            var line = ctx.CreateProxy<OtherLine>();
            line.Subject = s;
            ctx.OtherLines.Add(line);
            ctx.SaveChanges();
            id = s.ID;
        }
        using var provider = LogOn<TestSubjectsDbContext>(name, out var security);
        using var secured = (EFCoreObjectSpace)provider.CreateObjectSpace();
        var subject = secured.GetObjectByKey<OtherSubject>(id);
        Assert.Equal((tags, lines, shows), (subject.Tags == null ? "" : subject.TagText, subject.LineCount, new PermissionJudge(secured, security).ShowsOnlyReadable(subject)));
    }

    /// <summary>A record of an additional object space (a second DbContext, a tenant's shared data) is judged in its own space:
    /// the outer one knows neither the type nor the right security switch.</summary>
    [Theory, InlineData(Mine, false), InlineData(NotMine, true)]
    public void A_record_of_an_additional_object_space_is_judged_there(string denied, bool reads)
    {
        var (name, me) = Reader(r =>
        {
            r.AddTypePermission<OtherSubject>(SecurityOperations.Read, SecurityPermissionState.Allow);
            r.AddMemberPermission<OtherSubject>(SecurityOperations.Read, "Amount", denied, SecurityPermissionState.Deny);
        });
        Guid id;
        using (var ctx = db.NewSubjectsContext())
        {
            var s = ctx.CreateProxy<OtherSubject>();
            (s.Name, s.Amount, s.BuyerId) = ("Desk", 12, me);
            ctx.OtherSubjects.Add(s);
            ctx.SaveChanges();
            id = s.ID;
        }
        var note = Notified();
        Sql(note, "UPDATE {WorkflowNotification} SET Body = @body WHERE ID = @id", ("@body", "N={Name} A={Amount}"));
        Sql(note, "UPDATE i SET SubjectType = @type, SubjectId = @subject FROM {WorkflowInstance} i JOIN {WorkflowNotification} n ON n.InstanceID = i.ID WHERE n.ID = @id",
            ("@type", typeof(OtherSubject).FullName!), ("@subject", id));
        SetSnapshot(note, null);
        using var outerProvider = LogOn(name, out var security);
        using var innerProvider = new SecuredEFCoreObjectSpaceProvider<TestSubjectsDbContext>(security, XafTypesInfo.Instance, db.ConnectionString, (b, cs) => b.UseConnectionString(cs));
        using var outer = (EFCoreObjectSpace)outerProvider.CreateObjectSpace();
        using var inner = innerProvider.CreateObjectSpace();
        outer.AdditionalObjectSpaces.Add(inner);
        var judge = new PermissionJudge(outer, security);
        var subject = outer.GetObjectByKey<OtherSubject>(id);
        Assert.Equal(reads, judge.MayRead(subject, "Amount"));
        Assert.True(judge.MayRead(subject, "Name"));
        using var outbox = db.NewObjectSpace();
        // Readable by the database, but blanked by DevExpress in this space (F2): masked as well, for the other reason.
        Assert.Equal($"N=Desk A={M}", WorkflowNotifications.Render(outbox.GetObjectByKey<WorkflowNotification>(note), outer, security));
        inner.Dispose();   // a closed space holds nothing to show, and breaks nothing
        Assert.Equal($"N={M} A={M}", WorkflowNotifications.Render(outbox.GetObjectByKey<WorkflowNotification>(note), outer, security));
    }

    /// <summary>A record that only a non-secured additional space holds is not one the user may see: nobody checked it.</summary>
    [Fact] public void A_non_secured_additional_space_shows_a_user_no_record()
    {
        var (name, _) = Reader(_ => { });
        Guid id;
        using (var ctx = db.NewSubjectsContext())
        {
            var s = ctx.CreateProxy<OtherSubject>();
            s.Name = "Desk";
            ctx.OtherSubjects.Add(s);
            ctx.SaveChanges();
            id = s.ID;
        }
        using var outerProvider = LogOn(name, out var security);
        using var innerProvider = new SecuredEFCoreObjectSpaceProvider<TestSubjectsDbContext>(security, XafTypesInfo.Instance, db.ConnectionString, (b, cs) => b.UseConnectionString(cs));
        using var secured = (EFCoreObjectSpace)outerProvider.CreateObjectSpace();
        using var plain = (EFCoreObjectSpace)((INonsecuredObjectSpaceProvider)outerProvider).CreateNonsecuredObjectSpace();
        using var inner = ((INonsecuredObjectSpaceProvider)innerProvider).CreateNonsecuredObjectSpace();
        using var second = ((INonsecuredObjectSpaceProvider)innerProvider).CreateNonsecuredObjectSpace();
        secured.AdditionalObjectSpaces.Add(inner);
        plain.AdditionalObjectSpaces.Add(second);
        var type = secured.TypesInfo.FindTypeInfo(typeof(OtherSubject));
        Assert.Null(WorkflowNotifications.Subject(secured, type, id));
        Assert.NotNull(WorkflowNotifications.Subject(plain, type, id));
    }

    /// <summary>Blind round 1 and 2: a permission that names a fixed record (what XAF's criteria editor writes). The reader may
    /// not read that record, so DevExpress compares with null.</summary>
    [Theory]
    [InlineData("[Buyer] = {0}", true, false)]
    [InlineData("[Buyer] <> {0}", true, true)]
    [InlineData("[Buyer] = {0}", false, true)]
    [InlineData("Not([Buyer] = {0})", false, false)]
    [InlineData("[Buyer] In ({0})", true, false)]
    public void Criteria_that_name_a_record_are_judged(string criteria, bool deny, bool shows)
    {
        criteria = string.Format(criteria, $"##EFObject#{typeof(ApplicationUser).FullName}({buyer})#");
        var (name, _) = Reader(r =>
        {
            if (deny) r.AddTypePermission<PurchaseRequest>(SecurityOperations.Read, SecurityPermissionState.Allow);
            else r.AddMemberPermission<PurchaseRequest>(SecurityOperations.Read, "Title;Buyer", null, SecurityPermissionState.Allow);
            r.AddMemberPermission<PurchaseRequest>(SecurityOperations.Read, "Amount", criteria, deny ? SecurityPermissionState.Deny : SecurityPermissionState.Allow);
        }, subject: false);
        Assert.Equal($"T=Desk A={(shows ? "12.00" : M)}", RenderFor(Notified("T={Title} A={Amount}"), name));
    }

    /// <summary>Blind round 3: a calculated member over a reference that DevExpress emptied although the reader may see it.</summary>
    [Theory, InlineData(Mine, false), InlineData(null, true)]
    public void A_wrongly_emptied_reference_masks_a_calculated_member(string? criteria, bool shows)
    {
        var (name, me) = Reader(r =>
        {
            r.AddTypePermission<Desk>(SecurityOperations.Read, SecurityPermissionState.Allow);
            r.AddMemberPermission<OtherSubject>(SecurityOperations.Read, "Name;BuyerId;TicketId;DeskText", null, SecurityPermissionState.Allow);
            r.AddMemberPermission<OtherSubject>(SecurityOperations.Read, "Desk", criteria, SecurityPermissionState.Allow);
        });
        Guid id;
        using (var ctx = db.NewSubjectsContext())
        {
            var (s, desk) = (ctx.CreateProxy<OtherSubject>(), ctx.CreateProxy<Desk>());
            desk.Code = "D1";
            (s.Name, s.BuyerId, s.Desk) = ("Lamp", me, desk);
            ctx.OtherSubjects.Add(s);
            ctx.SaveChanges();
            id = s.ID;
        }
        using var provider = LogOn<TestSubjectsDbContext>(name, out var security);
        using var secured = (EFCoreObjectSpace)provider.CreateObjectSpace();
        var subject = secured.GetObjectByKey<OtherSubject>(id);
        Assert.Equal(shows ? "Lamp (D1)" : "Lamp ()", subject.DeskText);
        Assert.Equal(shows, new PermissionJudge(secured, security).ShowsOnlyReadable(subject));
    }

    /// <summary>Review round 2, F3: criteria without a SQL form mask, a failing database does not.</summary>
    [Fact] public void A_database_failure_is_no_judgement()
    {
        Assert.True(PermissionJudge.FromDatabase(new System.Reflection.TargetInvocationException(new InvalidOperationException("transient", new TimeoutException()))));
        Assert.False(PermissionJudge.FromDatabase(new System.Reflection.TargetInvocationException(new InvalidOperationException("no translation"))));
    }
}

/// <summary>Tests that change <c>SecurityStrategy.AutoAssociationReferencePropertyMode</c>, a static: not beside any other class.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class ReferenceModeCollection
{
    public const string Name = "Reference mode";
}
