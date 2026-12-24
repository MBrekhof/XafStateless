using DevExpress.EntityFrameworkCore.Security;
using DevExpress.ExpressApp;
using DevExpress.ExpressApp.EFCore;
using DevExpress.ExpressApp.EFCore.DataLocking;
using DevExpress.ExpressApp.Security;
using DevExpress.Persistent.Base;
using DevExpress.Persistent.BaseImpl.EF.PermissionPolicy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using XafStateless.Demo.Module.BusinessObjects;
using XafStateless.Engine;
using XafStateless.Module.BusinessObjects;
using XafStateless.Module.Services;

namespace XafStateless.Module.Tests;

/// <summary>Send email (CARD-3680) on a real database, each recipient with their own secured object space. The sign-in itself is a seam
/// here (it needs a whole XAF host); BackgroundWorkTests runs the real one in the demo.</summary>
public class WorkflowMailTests : IClassFixture<TestDb>
{
    const string M = WorkflowNotifications.Masked;
    const string Outside = "[SupplierEmail]";
    readonly TestDb db;
    readonly Clock clock = new();
    readonly FakeMail mail = new();
    readonly ServiceProvider services;
    readonly WorkflowRuntime rt;
    readonly WorkflowJobRunner runner;
    bool unsecured;   // the sign-in gives a space that checks nothing

    public WorkflowMailTests(TestDb db)
    {
        this.db = db;
        services = Services(mail);
        (rt, runner) = (services.GetRequiredService<WorkflowRuntime>(), Runner(services));
        using var os = db.NewObjectSpace();
        if (os.FirstOrDefault<PermissionPolicyRole>(r => r.Name == "Desk") == null)
        {
            var (desk, all, noAmount) = (Role(os, "Desk"), Role(os, "All"), Role(os, "NoAmount"));
            Role(os, "Empty");
            all.AddTypePermission<PurchaseRequest>(SecurityOperations.Read, SecurityPermissionState.Allow);
            noAmount.AddTypePermission<PurchaseRequest>(SecurityOperations.Read, SecurityPermissionState.Allow);
            noAmount.AddMemberPermission<PurchaseRequest>(SecurityOperations.Read, nameof(PurchaseRequest.Amount), null, SecurityPermissionState.Deny);
            User(os, "ann", true, desk, all);
            User(os, "bob", true, desk, noAmount);
            User(os, "carol", true, desk);          // may read nothing
            User(os, "dave", true, desk, all);
            User(os, "gone", false, desk, all);     // inactive
            os.CommitChanges();
            foreach (var u in os.GetObjects<ApplicationUser>()) ((ISecurityUserWithLoginInfo)u).CreateUserLoginInfo(SecurityDefaults.PasswordAuthentication, os.GetKeyValueAsString(u));
            os.CommitChanges();
        }
        using var ctx = db.NewDbContext();   // the runner takes any due row: leave none of an earlier test
        ctx.Database.ExecuteSqlRaw("UPDATE [WorkflowJobRuns] SET DueUtc = NULL");
    }

    static PermissionPolicyRole Role(IObjectSpace os, string name)
    {
        var role = os.CreateObject<PermissionPolicyRole>();
        role.Name = name;
        return role;
    }

    static void User(IObjectSpace os, string name, bool active, params PermissionPolicyRole[] roles)
    {
        var user = os.CreateObject<ApplicationUser>();
        (user.UserName, user.IsActive) = (name, active);
        user.SetPassword("");
        foreach (var r in roles) user.Roles.Add(r);
    }

    sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>As a host with XAF security makes them: a SecuredEFCoreObjectSpace whose context has its security switched off.</summary>
    sealed class Spaces(TestDb db) : INonSecuredObjectSpaceFactory
    {
        readonly INonsecuredObjectSpaceProvider provider = Provider(db, new SecurityStrategyComplex(typeof(ApplicationUser), typeof(PermissionPolicyRole), new AuthenticationStandard()));
        public IObjectSpace CreateNonSecuredObjectSpace(Type objectType) => provider.CreateNonsecuredObjectSpace();
    }

    static SecuredEFCoreObjectSpaceProvider<DemoEFCoreDbContext> Provider(TestDb db, SecurityStrategyComplex security) =>
        new(security, XafTypesInfo.Instance, db.ConnectionString,
            (builder, cs) => { builder.UseConnectionString(cs); builder.AddInterceptors(new EFCoreOptimisticLockInterceptor()); });

    sealed class FakeMail : IWorkflowMail
    {
        public readonly List<WorkflowMailMessage> Sent = [];
        public Func<string, string?> Address = name => $"{name}@example.com";
        public Func<WorkflowMailMessage, bool> Refuses = _ => false;
        public IReadOnlyCollection<string>? Released = ["SupplierEmail", "Title"];
        public string? AddressOf(ISecurityUser user) => Address(user.UserName);
        public IReadOnlyCollection<string>? OutsideFields(Type subjectType) => Released;
        public Task SendAsync(WorkflowMailMessage m, CancellationToken cancellation)
        {
            if (Refuses(m)) throw new InvalidOperationException($"mailbox {m.To} unavailable");
            Sent.Add(m);
            return Task.CompletedTask;
        }
    }

    ServiceProvider Services(IWorkflowMail? mail)
    {
        var s = new ServiceCollection();
        s.AddLogging();
        s.AddSingleton<TimeProvider>(clock);
        s.AddSingleton<INonSecuredObjectSpaceFactory>(new Spaces(db));
        s.AddScoped<ISecurityStrategyBase>(_ => new SecurityStrategyComplex(typeof(ApplicationUser), typeof(PermissionPolicyRole), new AuthenticationStandard()));
        if (mail != null) s.AddSingleton(mail);
        s.AddXafStateless();
        return s.BuildServiceProvider();
    }

    WorkflowJobRunner Runner(ServiceProvider services)
    {
        var r = services.GetRequiredService<WorkflowJobRunner>();
        r.SignIn = (scope, user, _) =>
        {
            var security = (SecurityStrategyComplex)scope.GetRequiredService<ISecurityStrategyBase>();
            var provider = Provider(db, security);
            ((AuthenticationStandard)security.Authentication).SetLogonParameters(new AuthenticationStandardLogonParameters(user.UserName, ""));
            using (var logon = ((INonsecuredObjectSpaceProvider)provider).CreateNonsecuredObjectSpace()) security.Logon(logon);
            return unsecured ? ((INonsecuredObjectSpaceProvider)provider).CreateNonsecuredObjectSpace() : provider.CreateObjectSpace();
        };
        return r;
    }

    static EffectDef Mail(string target, string subject = "{Title}: {Amount}", string text = "Costs {Amount}.", string? address = null) =>
        new(EffectKind.SendEmail, target, text) { MailSubject = subject, Address = address };

    static WorkflowDef Flow(params EffectDef[] effects) => new($"mail-{Guid.NewGuid():N}", 1, "draft",
        [new("draft", "Draft", StateKind.Manual), new("sent", "Sent", StateKind.Manual, OnEntry: effects), new("end", "End", StateKind.Final)],
        [new("draft", "Send", "sent"), new("sent", "Close", "end")]);

    DefinitionResult Publish(WorkflowDef def)
    {
        using var os = db.NewObjectSpace();
        var d = DefinitionMapper.ToDraft(os, def, typeof(PurchaseRequest).FullName!);
        os.CommitChanges();
        return services.GetRequiredService<DefinitionService>().Publish(os, d, "tester", WorkflowRoleCatalog.Names(os));
    }

    static void Change(TestDb db, Action<IObjectSpace> change)
    {
        using var os = db.NewObjectSpace();
        change(os);
        os.CommitChanges();
    }

    ApplicationUser UserOf(IObjectSpace os, string name) => os.FirstOrDefault<ApplicationUser>(u => u.UserName == name)!;

    /// <summary>A "Desk" request for 12 that was sent through a workflow with these effects.</summary>
    Guid Sent(EffectDef effect, Action<IObjectSpace, PurchaseRequest>? with = null, Guid? startedBy = null)
    {
        var def = Flow(effect);
        var r = Publish(def);
        Assert.True(r.Ok, string.Join("; ", r.Messages));
        Guid id = default;
        Change(db, os =>
        {
            var pr = os.CreateObject<PurchaseRequest>();
            (pr.Title, pr.Amount, pr.SupplierEmail) = ("Desk", 12, "sales@supplier.example");
            with?.Invoke(os, pr);
            id = pr.ID;
        });
        var caller = db.Caller("starter") with { UserId = startedBy };
        var started = rt.Start(caller, typeof(PurchaseRequest), id, def.Name);
        Assert.True(started.Ok, started.Message);
        var fired = rt.Fire(caller, typeof(PurchaseRequest), id, "Send");
        Assert.True(fired.Ok, fired.Message);
        return id;
    }

    List<WorkflowJobRun> Rows(Guid id) =>
        db.NewObjectSpace().GetObjectsQuery<WorkflowJobRun>().Where(r => r.Instance!.SubjectId == id).OrderBy(r => r.Recipient).ToList();

    async Task Run() { while (await runner.RunNextAsync()) { } }

    /// <summary>The one row, after the runner had its turn.</summary>
    async Task<WorkflowJobRun> Ran(Guid id)
    {
        await Run();
        return Assert.Single(Rows(id));
    }

    [Fact] public async Task A_role_gets_one_mail_per_user_each_with_what_they_may_read()
    {
        mail.Refuses = m => m.To.StartsWith("dave");
        var id = Sent(Mail("Desk"));
        Assert.Equal(["ann", "bob", "carol", "dave"], Rows(id).Select(r => r.Recipient));   // not the inactive user
        Assert.All(Rows(id), r => Assert.Equal(("Desk", "Costs {Amount}.", "{Title}: {Amount}", false), (r.Target, r.Argument, r.MailSubject, r.WorkflowWaits)));
        Change(db, os => os.GetObjectByKey<PurchaseRequest>(id).Title = "changed");   // the mail tells what it was at that moment

        await Run();
        Assert.Equal([("ann@example.com", "Desk: 12.00", "Costs 12.00."), ("bob@example.com", $"Desk: {M}", $"Costs {M}.")],
            mail.Sent.Select(m => (m.To, m.Subject, m.Text)).Order());
        var rows = Rows(id);
        Assert.Equal([JobRunState.Done, JobRunState.Done, JobRunState.Skipped, JobRunState.Pending], rows.Select(r => r.State));
        Assert.Contains("may not read", rows[2].Message);
        Assert.Contains("InvalidOperationException", rows[3].Message);
        Assert.All(rows, r => Assert.DoesNotContain("example", r.Message ?? ""));

        mail.Refuses = _ => false;
        clock.Now = clock.Now.AddMinutes(1);
        await Run();
        Assert.Equal(["ann@example.com", "bob@example.com", "dave@example.com"], mail.Sent.Select(m => m.To).Order());
        Assert.Equal((JobRunState.Done, 2), (Rows(id)[3].State, Rows(id)[3].Attempts));
        Assert.Equal(rows[3].ID, mail.Sent[^1].RunId);
    }

    [Fact] public async Task A_mail_server_that_stays_away_fails_after_five_attempts_and_can_be_tried_again()
    {
        mail.Refuses = _ => true;
        var id = Sent(Mail(Outside, "Hello", "Hello"));
        foreach (var pause in new[] { 1, 5, 30, 120 })
        {
            var waiting = await Ran(id);
            Assert.Equal((JobRunState.Pending, clock.Now.UtcDateTime.AddMinutes(pause)), (waiting.State, waiting.DueUtc));
            clock.Now = clock.Now.AddMinutes(pause);
        }
        var row = await Ran(id);
        Assert.Equal((JobRunState.Failed, 5, null), (row.State, row.Attempts, row.DueUtc));
        Assert.DoesNotContain("supplier.example", row.Message);

        mail.Refuses = _ => false;
        Assert.True(runner.TryAgain(db.Caller("admin"), row.ID).Ok);
        Assert.Equal(JobRunState.Done, (await Ran(id)).State);
        Assert.Equal("sales@supplier.example", Assert.Single(mail.Sent).To);
    }

    [Fact] public async Task The_requester_and_a_user_member_get_a_mail()
    {
        Guid ann, bob;
        using (var os = db.NewObjectSpace()) (ann, bob) = (UserOf(os, "ann").ID, UserOf(os, "bob").ID);
        await Ran(Sent(Mail(EffectDef.Requester), startedBy: ann));
        await Ran(Sent(Mail("@Buyer"), (os, pr) => pr.Buyer = os.GetObjectByKey<ApplicationUser>(bob)));
        Assert.Equal(["ann@example.com", "bob@example.com"], mail.Sent.Select(m => m.To));
    }

    [Theory, InlineData("@Buyer", "'Buyer' was empty"), InlineData(EffectDef.Requester, "without a user"), InlineData("Empty", "no active users")]
    public async Task Nobody_to_send_to_shows_as_a_failed_row(string target, string reason)
    {
        var row = await Ran(Sent(Mail(target)));
        Assert.Equal((JobRunState.Failed, target, 1, null), (row.State, row.Recipient, row.Attempts, row.DueUtc));
        Assert.Contains(reason, row.Message);
        Assert.Empty(mail.Sent);
    }

    [Fact] public async Task Who_lost_the_role_or_became_inactive_before_sending_is_skipped()
    {
        Change(db, os =>
        {
            var temp = Role(os, "Temp");
            foreach (var name in new[] { "leaver", "mover" }) User(os, name, true, temp, os.FirstOrDefault<PermissionPolicyRole>(r => r.Name == "All")!);
        });
        var id = Sent(Mail("Temp"));
        Change(db, os =>
        {
            UserOf(os, "leaver").IsActive = false;
            var mover = UserOf(os, "mover");
            mover.Roles.Remove(mover.Roles.Single(r => r.Name == "Temp"));
        });
        await Run();
        Assert.Equal([(JobRunState.Skipped, "the user is no longer active"), (JobRunState.Skipped, "the user no longer has the role 'Temp'")], Rows(id).Select(r => (r.State, r.Message)));
        Assert.Empty(mail.Sent);
    }

    [Theory, InlineData(null, "no e-mail address"), InlineData(" ", "no e-mail address"), InlineData("a@example.com, b@example.com", "exactly one")]
    public async Task A_user_without_one_address_fails_without_retry(string? address, string reason)
    {
        mail.Address = _ => address;
        Guid ann;
        using (var os = db.NewObjectSpace()) ann = UserOf(os, "ann").ID;
        var row = await Ran(Sent(Mail(EffectDef.Requester), startedBy: ann));
        Assert.Equal((JobRunState.Failed, null), (row.State, row.DueUtc));
        Assert.Contains(reason, row.Message);
        Assert.DoesNotContain("example", row.Message);
    }

    static void Sql(TestDb db, string sql, object id)
    {
        using var ctx = db.NewDbContext();
        Assert.Equal(1, ctx.Database.ExecuteSqlRaw(sql, id));
    }

    [Fact] public async Task A_record_deleted_before_sending_fails_the_row()
    {
        var id = Sent(Mail(Outside, "Hello", "Hello"));
        Sql(db, "UPDATE [PurchaseRequests] SET GCRecord = 1 WHERE ID = {0}", id);
        var row = await Ran(id);
        Assert.Equal((JobRunState.Failed, 1, "the record does not exist any more"), (row.State, row.Attempts, row.Message));
        Assert.Empty(mail.Sent);
    }

    /// <summary>One look at the record decides: it does not become a mail of asterisks when the record disappears a moment later.</summary>
    [Fact] public async Task A_record_deleted_while_the_mail_is_made_does_not_mask_it()
    {
        Guid ann;
        using (var os = db.NewObjectSpace()) ann = UserOf(os, "ann").ID;
        var id = Sent(Mail(EffectDef.Requester, "{Title}", "{Title}"), startedBy: ann);
        mail.Address = name =>
        {
            Sql(db, "UPDATE [PurchaseRequests] SET GCRecord = 1 WHERE ID = {0}", id);
            return $"{name}@example.com";
        };
        await Run();
        Assert.Equal(("Desk", "Desk"), (Assert.Single(mail.Sent).Subject, mail.Sent[0].Text));
    }

    [Fact] public async Task A_brace_in_the_subject_and_one_in_the_text_are_no_placeholder()
    {
        var row = await Ran(Sent(Mail(EffectDef.FixedAddress, "Ref {", "42} {Title}", "info@example.com")));
        Assert.Equal((JobRunState.Done, null), (row.State, row.Message));
        Assert.Equal(("Ref {", "42} Desk"), (Assert.Single(mail.Sent).Subject, mail.Sent[0].Text));
    }

    [Theory, InlineData("a@example.com", true), InlineData("a\u2028b@example.com", false), InlineData("a\u2029b@example.com", false), InlineData("a\nb@example.com", false)]
    public void An_address_has_no_line_separator(string address, bool ok) => Assert.Equal(ok, WorkflowMailJob.IsAddress(address));

    /// <summary>Releasing a field does not make it readable: a hidden member stays out, and an unknown one is named.</summary>
    [Theory, InlineData("{SortKey}", "'SortKey' cannot be read"), InlineData("{Nope}", "'Nope' is not a member")]
    public void A_released_field_must_still_be_one_a_workflow_may_read(string text, string reason)
    {
        using var os = db.NewObjectSpace();
        Assert.Contains(reason, WorkflowMailJob.OutsideProblem(os.TypesInfo.FindTypeInfo(typeof(PurchaseRequest)),
            Mail(EffectDef.FixedAddress, "Hello", text, "info@example.com"), ["SortKey", "Nope"]));
    }

    [Fact] public async Task An_outside_mail_uses_the_values_of_that_moment_and_never_shows_the_address()
    {
        var id = Sent(Mail(Outside, "Order {Title}", "We order {Title}."), (_, pr) => pr.Title = "Desk\r\nBcc: all@example.com");
        Change(db, os =>
        {
            var pr = os.GetObjectByKey<PurchaseRequest>(id);
            (pr.SupplierEmail, pr.Title) = ("other@supplier.example", "changed");
        });
        var row = await Ran(id);
        Assert.Equal((JobRunState.Done, Outside, "Sent", null), (row.State, row.Recipient, row.Outcome, row.Message));
        var sent = Assert.Single(mail.Sent);
        Assert.Equal(("sales@supplier.example", "Order Desk  Bcc: all@example.com", "We order Desk\r\nBcc: all@example.com."), (sent.To, sent.Subject, sent.Text));
    }

    [Theory, InlineData("", "is empty"), InlineData("a@example.com;b@example.com", "exactly one"), InlineData("Ann <a@example.com>", "exactly one"),
     InlineData("a@example.com\nBcc: b@example.com", "exactly one"), InlineData("nobody", "exactly one")]
    public async Task An_address_field_must_hold_one_address(string value, string reason)
    {
        var row = await Ran(Sent(Mail(Outside, "Hello", "Hello"), (_, pr) => pr.SupplierEmail = value));
        Assert.Equal((JobRunState.Failed, 1), (row.State, row.Attempts));
        Assert.Contains(reason, row.Message);
        Assert.DoesNotContain("example", row.Message);
        Assert.Empty(mail.Sent);
    }

    [Fact] public async Task A_field_withdrawn_after_publishing_stops_the_mail()
    {
        var text = Sent(Mail(Outside, "Hello", "{Title}"));
        mail.Released = ["SupplierEmail"];
        var row = await Ran(text);
        Assert.Equal((JobRunState.Failed, 1, null), (row.State, row.Attempts, row.DueUtc));
        Assert.Contains("'Title' is not released", row.Message);

        var address = Sent(Mail(Outside, "Hello", "Hello"));
        mail.Released = [];
        Assert.Contains("'SupplierEmail' is not released", (await Ran(address)).Message);

        var fixedText = Sent(Mail(EffectDef.FixedAddress, "Hello", "Hello", "info@example.com"));   // still allowed with an empty list
        Assert.Equal((JobRunState.Done, "info@example.com"), ((await Ran(fixedText)).State, Assert.Single(mail.Sent).To));

        var none = Sent(Mail(EffectDef.FixedAddress, "Hello", "Hello", "info@example.com"));
        mail.Released = null;
        Assert.Contains("does not allow mail to outside", (await Ran(none)).Message);
        Assert.Single(mail.Sent);
    }

    [Fact] public async Task Without_the_permissions_of_the_user_nothing_is_sent()
    {
        unsecured = true;
        Guid ann;
        using (var os = db.NewObjectSpace()) ann = UserOf(os, "ann").ID;
        Assert.Contains("permissions of the user cannot be checked", (await Ran(Sent(Mail(EffectDef.Requester), startedBy: ann))).Message);
        Assert.Empty(mail.Sent);
    }

    [Fact] public async Task A_host_that_no_longer_sends_mail_fails_the_row()
    {
        var id = Sent(Mail(Outside, "Hello", "Hello"));
        using var without = Services(null);
        Assert.True(await Runner(without).RunNextAsync());
        Assert.Contains("does not send mail", Assert.Single(Rows(id)).Message);
    }

    [Theory]
    [InlineData("@Buyer", "", "text", null, "needs a subject and a text")]
    [InlineData("@Buyer", "subject", " ", null, "needs a subject and a text")]
    [InlineData("@Buyer", "{Nope}", "text", null, "'{Nope}' is not a member")]
    [InlineData("@Buyer", "subject", "{SortKey}", null, "cannot be read by a workflow")]
    [InlineData("@Nope", "subject", "text", null, "'Nope' is not a reference")]
    [InlineData("Nope", "subject", "text", null, "role 'Nope' does not exist")]
    [InlineData(Outside, "{Amount}", "text", null, "'Amount' is not released")]
    [InlineData(Outside, "subject", "{Buyer.UserName}", null, "'Buyer.UserName' is not released")]
    [InlineData(Outside, "subject", "{Buyer}", null, "'Buyer' is not a stored value")]
    [InlineData(Outside, "subject", "{Summary}", null, "'Summary' is not a stored value")]
    [InlineData("[Title2]", "subject", "text", null, "'Title2' is not released")]
    [InlineData("[Revisions]", "subject", "text", null, "'Revisions' is not a text field")]
    [InlineData(EffectDef.FixedAddress, "subject", "text", null, "exactly one e-mail address")]
    [InlineData(EffectDef.FixedAddress, "subject", "text", "a@example.com,b@example.com", "exactly one e-mail address")]
    public void Publish_refuses(string target, string subject, string text, string? address, string reason)
    {
        mail.Released = ["SupplierEmail", "Title", "Buyer", "Summary", "Revisions"];
        var r = Publish(Flow(Mail(target, subject, text, address)));
        Assert.False(r.Ok);
        Assert.Contains(r.Messages, m => m.Contains(reason));
    }

    [Fact] public void Publish_refuses_mail_the_host_does_not_offer()
    {
        mail.Released = null;
        Assert.Contains(Publish(Flow(Mail(Outside, "Hello", "Hello"))).Messages, m => m.Contains("does not allow mail to outside"));
        using var os = db.NewObjectSpace();
        var env = new XafWorkflowEnvironment([], os.TypesInfo.FindTypeInfo(typeof(PurchaseRequest)));
        Assert.Contains(nameof(IWorkflowMail), env.CheckEffect(Mail("@Buyer")));
    }

    [Fact] public void Subject_and_address_survive_storing_and_a_new_draft()
    {
        var def = Flow(Mail(EffectDef.FixedAddress, "Hello", "Text", "info@example.com"));
        Assert.True(Publish(def).Ok);
        using var os = db.NewObjectSpace();
        var store = services.GetRequiredService<DefinitionStore>();
        Assert.Equal(def.State("sent").Effects, store.Get(os, store.Published(os, def.Name)!.ID).State("sent").Effects);
        var draft = services.GetRequiredService<DefinitionService>().NewDraft(os, def.Name);
        Assert.Equal(def.State("sent").Effects, DefinitionMapper.ToDef(draft).State("sent").Effects);
    }

    [Fact] public void The_designer_picks_from_users_released_fields_and_roles()
    {
        using var os = db.NewObjectSpace();
        var d = DefinitionMapper.ToDraft(os, Flow(Mail("Desk")), typeof(PurchaseRequest).FullName!);
        IStringLookupSource effect = d.States.Single(s => s.Key == "sent").Effects.Single();
        IEnumerable<string> Values(IReadOnlyCollection<string>? released) =>
            effect.LookupValues(nameof(WorkflowEffect.Target), HostLookups.None with { RoleNames = () => ["Desk"], OutsideFields = _ => released });
        Assert.Equal([EffectDef.Requester, "@Approver", "@Buyer", Outside, "[Title]", EffectDef.FixedAddress, "Desk"], Order(Values(["Title", "SupplierEmail", "Amount"])));
        Assert.Equal([EffectDef.Requester, "@Approver", "@Buyer", "Desk"], Order(Values(null)));
        Assert.Equal("Fixed address", effect.LookupText(nameof(WorkflowEffect.Target), EffectDef.FixedAddress));

        // The user members come in the order of the type info.
        static IEnumerable<string> Order(IEnumerable<string> v) { var l = v.ToList(); return [l[0], .. l.Skip(1).Take(2).Order(), .. l.Skip(3)]; }
    }
}
