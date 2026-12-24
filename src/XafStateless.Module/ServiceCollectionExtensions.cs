using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using XafStateless.Module.Services;

namespace XafStateless.Module;

public static class ServiceCollectionExtensions
{
    /// <summary>The only registration call a host makes for the module's services. Hosted services (timer, notification
    /// dispatcher, job loop) stay host-owned. TimeProvider is TryAdd'ed so a test or host can pre-register a fake clock. The
    /// catalogs collect every <see cref="IWorkflowAction"/> and <see cref="IWorkflowJob"/> the host registers, before or after this call.</summary>
    public static IServiceCollection AddXafStateless(this IServiceCollection s)
    {
        s.AddSingleton<WorkflowActionCatalog>();
        s.AddSingleton<WorkflowJobCatalog>();
        s.AddSingleton<DefinitionStore>();
        s.AddSingleton<DefinitionService>();
        s.AddSingleton<WorkflowRuntime>();
        s.AddSingleton<WorkflowJobRunner>();
        s.TryAddSingleton(TimeProvider.System);
        return s;
    }
}
