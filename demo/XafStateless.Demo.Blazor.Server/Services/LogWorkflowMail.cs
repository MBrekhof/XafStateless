using DevExpress.ExpressApp.Security;
using XafStateless.Demo.Module.BusinessObjects;
using XafStateless.Module.Services;

namespace XafStateless.Demo.Blazor.Server.Services;

/// <summary>The demo's mail (CARD-3680): writes to the log instead of a mail server. A real host sends with its own mail package here, and
/// takes the address from its user class; the demo's users have none, so it makes one up.</summary>
public sealed class LogWorkflowMail(ILogger<LogWorkflowMail> log) : IWorkflowMail
{
    public string? AddressOf(ISecurityUser user) => $"{user.UserName.ToLowerInvariant()}@example.com";

    public Task SendAsync(WorkflowMailMessage mail, CancellationToken cancellation)
    {
        log.LogInformation("Mail {RunId} to {To}: {Subject}\n{Text}", mail.RunId, mail.To, mail.Subject, mail.Text);
        return Task.CompletedTask;
    }

    /// <summary>A supplier may be told the title of a request, not its amount.</summary>
    public IReadOnlyCollection<string>? OutsideFields(Type subjectType) =>
        subjectType == typeof(PurchaseRequest) ? [nameof(PurchaseRequest.SupplierEmail), nameof(PurchaseRequest.Title)] : null;
}
