using DevExpress.ExpressApp;
using XafStateless.Demo.Module.BusinessObjects;
using XafStateless.Engine;
using XafStateless.Module.Services;

namespace XafStateless.Demo.Blazor.Server.Services;

/// <summary>The demo's one job, "import-prices" (CARD-3680): a stand-in for work that takes a while. It imports nothing; it reads the
/// request through its own object space and ends as Rejected when the amount is zero and as Failed when it is negative, so that a workflow has something to react to.</summary>
public sealed class ImportPricesJob(ILogger<ImportPricesJob> log) : IWorkflowJob
{
    public string Name => "import-prices";
    public IReadOnlyList<string> Outcomes => ["Done", "Rejected"];

    public async Task<WorkflowJobResult> RunAsync(WorkflowJobContext context, CancellationToken cancellation)
    {
        log.LogInformation("Importing prices, attempt {Attempt}: {Argument}", context.Attempt, context.Argument);
        await Task.Delay(TimeSpan.FromSeconds(2), cancellation);
        using var os = context.Services.GetRequiredService<INonSecuredObjectSpaceFactory>().CreateNonSecuredObjectSpace<PurchaseRequest>();
        return os.GetObjectByKey<PurchaseRequest>(context.SubjectId)?.Amount switch
        {
            > 0 => new("Done", "Prices imported"),
            < 0 => new(EffectDef.JobFailed, "The amount is negative"),
            _ => new("Rejected", "The request has no amount"),
        };
    }
}
