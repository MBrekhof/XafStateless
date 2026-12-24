using System.Net.Mail;
using DevExpress.ExpressApp;
using DevExpress.ExpressApp.DC;
using DevExpress.ExpressApp.Security;
using Microsoft.Extensions.DependencyInjection;
using XafStateless.Engine;
using XafStateless.Module.BusinessObjects;
using XafStateless.Module.Controllers;

namespace XafStateless.Module.Services;

/// <summary>
/// How the host sends the mails of <see cref="EffectKind.SendEmail"/> effects (CARD-3680). Registered in DI as a singleton; without
/// it a definition with Send email cannot be published. The module decides who gets a mail and what they may read in it; this
/// only knows addresses and a mail server.
/// </summary>
public interface IWorkflowMail
{
    /// <summary>The e-mail address of a user of the application, asked just before sending; null: they have none.</summary>
    string? AddressOf(ISecurityUser user);

    /// <summary>Sends one plain-text mail to one address. An exception means: try again later (after 1, 5, 30 and 120 minutes, five
    /// attempts in all); its text goes to the log only. A mail can be sent twice, when the server took it but the answer was lost.</summary>
    Task SendAsync(WorkflowMailMessage mail, CancellationToken cancellation);

    /// <summary>What may leave the application for records of <paramref name="subjectType"/>: the member paths a mail to an address
    /// outside it (a field of the record or a fixed address) may show in subject and text, and the fields it may take the address
    /// from. A path counts exactly as written: <c>Supplier.Name</c> releases nothing else of the supplier. Empty: fixed text to a
    /// fixed address only. Null, the default: no such mail at all.</summary>
    IReadOnlyCollection<string>? OutsideFields(Type subjectType) => null;
}

/// <param name="RunId">The same on every attempt: for a Message-Id, or to recognise a mail already sent.</param>
public sealed record WorkflowMailMessage(string To, string Subject, string Text, Guid RunId);

/// <summary>Sends the mail of one <see cref="WorkflowJobRun"/>, run by <see cref="WorkflowJobRunner"/> as any other job. Its results never
/// name an address: designers read them.</summary>
sealed class WorkflowMailJob(IWorkflowMail mail, Func<IServiceProvider, ISecurityUser, Type, IObjectSpace> signIn) : IWorkflowJob
{
    /// <summary>What the Background work list shows as the job. A host's job may have the same name: a mail is known by its Target.</summary>
    internal const string Caption = "Send email";
    internal const string Skipped = "Skipped";
    const string Sent = "Sent";

    public string Name => Caption;
    public TimeSpan TimeLimit => TimeSpan.FromMinutes(2);
    public int MaxAttempts => 5;

    public async Task<WorkflowJobResult> RunAsync(WorkflowJobContext context, CancellationToken cancellation)
    {
        var (message, refusal) = Compose(context);   // its object spaces are closed before the mail server is asked
        if (message == null) return refusal!;
        await mail.SendAsync(message, cancellation);
        return new(Sent);
    }

    (WorkflowMailMessage? Message, WorkflowJobResult? Refusal) Compose(WorkflowJobContext context)
    {
        static (WorkflowMailMessage?, WorkflowJobResult?) Fail(string why) => (null, new(EffectDef.JobFailed, why));
        static (WorkflowMailMessage?, WorkflowJobResult?) Skip(string why) => (null, new(Skipped, why));

        using var plain = context.Services.GetRequiredService<INonSecuredObjectSpaceFactory>().CreateNonSecuredObjectSpace(typeof(WorkflowJobRun));
        if (plain.GetObjectByKey<WorkflowJobRun>(context.RunId) is not { Target: { } target } run) return Fail("the mail does not exist any more");
        var type = plain.TypesInfo.FindTypeInfo(context.SubjectType);
        // One look at the record decides, for the check and for the text: a second one could find it gone and send asterisks.
        var loaded = new Dictionary<(Type, object), object?>();
        if (WorkflowNotifications.Subject(plain, type, context.SubjectId, loaded) == null) return Fail("the record does not exist any more");
        if (WorkflowNotifications.Parse(context.Argument) is not { } values) return Fail("the stored values of the mail cannot be read");

        var effect = new EffectDef(EffectKind.SendEmail, target, run.Argument) { MailSubject = run.MailSubject };
        WorkflowMailMessage Message(string to, IObjectSpace space, IRequestSecurityStrategy? security)
        {
            string Render(string template) => WorkflowNotifications.Render(template, type, context.SubjectId, values, space, security, loaded);
            return new(to, OneLine(Render(run.MailSubject ?? "")), Render(run.Argument), context.RunId);
        }

        if (effect.IsOutside)
        {
            // Again here: the host may have withdrawn a field after the definition was published.
            if (OutsideProblem(type, effect, mail.OutsideFields(type.Type)) is { } problem) return Fail(problem);
            var (where, address) = EffectDef.AddressField(target) is { } field ? (target, values.GetValueOrDefault(field)?.Text) : ("the fixed address", run.Recipient);
            if (string.IsNullOrWhiteSpace(address)) return Fail($"{where} is empty");
            return IsAddress(address.Trim()) ? (Message(address.Trim(), plain, null), null) : Fail($"{where} does not hold exactly one e-mail address");
        }

        if (run.UserId is not { } userId)
            return Fail(target == EffectDef.Requester ? "the workflow was started without a user"
                : EffectDef.UserMember(target) is { } member ? $"'{member}' was empty or an inactive user" : $"the role '{target}' had no active users");
        if (context.Services.GetService<ISecurityStrategyBase>() is not { UserType: { } userType } strategy) return Fail("this application has no users");
        if (plain.GetObjectByKey(userType, userId) is not ISecurityUser { IsActive: true } user) return Skip("the user is no longer active");
        if (target != EffectDef.Requester && EffectDef.UserMember(target) == null && !WorkflowCommand.RoleNames(user).Contains(target))
            return Skip($"the user no longer has the role '{target}'");

        using var own = signIn(context.Services, user, type.Type);
        if (!PermissionJudge.IsSecured(own) || strategy is not IRequestSecurityStrategy security) return Fail("the permissions of the user cannot be checked");
        loaded.Clear();   // from here on: as the user sees it
        if (WorkflowNotifications.Subject(own, type, context.SubjectId, loaded) == null) return Skip("the user may not read the record");
        var to = mail.AddressOf(user)?.Trim();
        if (string.IsNullOrEmpty(to)) return Fail("the user has no e-mail address");
        return IsAddress(to) ? (Message(to, own, security), null) : Fail("the user does not have exactly one valid e-mail address");
    }

    /// <summary>Signs <paramref name="user"/> in within the job's own scope, as DevExpress describes it for work without a request (docs
    /// 404929), and opens an object space with their permissions.</summary>
    internal static IObjectSpace SignIn(IServiceProvider services, ISecurityUser user, Type type)
    {
        var result = services.GetRequiredService<SignInManager>().SignIn(user);
        if (!result.Succeeded) throw new InvalidOperationException("the recipient of a workflow mail could not be signed in", result.Error);
        return services.GetRequiredService<IObjectSpaceFactory>().CreateObjectSpace(type);
    }

    /// <summary>A value with a line break would otherwise add headers to the mail.</summary>
    static string OneLine(string text) => string.Concat(text.Select(c => BreaksLine(c) ? ' ' : c)).Trim();

    static bool BreaksLine(char c) => char.IsControl(c) || c is '\u2028' or '\u2029';

    /// <summary>Exactly one bare address: no display name, no list, no line break.</summary>
    internal static bool IsAddress(string text) => !text.Any(BreaksLine) && MailAddress.TryCreate(text, out var a) && a.Address == text;

    /// <summary>Why this mail may not go to an address outside the application, by what the host <paramref name="released"/>; null: it may.
    /// Checked at publish and again before sending.</summary>
    internal static string? OutsideProblem(ITypeInfo type, EffectDef effect, IReadOnlyCollection<string>? released)
    {
        if (released == null) return $"this application does not allow mail to outside addresses for {type.Name}";
        var field = EffectDef.AddressField(effect.Target);
        foreach (var path in XafWorkflowEnvironment.Placeholders(effect.MailSubject, effect.Value).Concat(field is null ? [] : [field]))
        {
            if (!released.Contains(path, StringComparer.Ordinal)) return $"'{path}' is not released for mail to outside addresses";
            if (type.FindMember(path) is not { } member) return $"'{path}' is not a member of {type.Name}";
            if (WorkflowMembers.FirstUnreadable(type, member) != null) return $"'{path}' cannot be read by a workflow";
            // A calculated member reads others that nobody released; so does a reference, which shows its default member.
            if (member.MemberTypeInfo is { IsPersistent: true } || member.GetPath().Any(h => !h.IsPersistent || h.IsList))
                return $"'{path}' is not a stored value, so it cannot be used in mail to outside addresses";
            if (path == field && member.MemberType != typeof(string)) return $"'{path}' is not a text field, so it cannot hold an address";
        }
        return null;
    }
}
