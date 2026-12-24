using XafStateless.Engine;

namespace XafStateless.Module.Services;

/// <summary>
/// Work of the host that a <see cref="EffectKind.StartJob"/> effect starts after its state is saved (CARD-3680): an import, a call
/// to another system. Registered in DI as a singleton (<c>services.AddSingleton&lt;IWorkflowJob, ImportPricesJob&gt;()</c>), picked
/// by <see cref="Name"/> in the designer, checked at publish, run by <see cref="WorkflowJobRunner"/>. On a Background state the
/// workflow waits and leaves by the transition named after the outcome; on any other state it does not wait.
/// <para><b>Jobs are trusted host code</b>: they run without a user and outside the workflow's save. A job opens and saves its own
/// object spaces, and does not touch workflow rows. Field locks of the current state apply to it: let the next state change the
/// subject (Set field, Run action), in the same save as the transition.</para>
/// <para><b>A job can run twice</b>: after a crash, or when saving its result failed. <see cref="WorkflowJobContext.RunId"/> is the
/// same on every attempt, so a job can recognise work it already did.</para>
/// </summary>
public interface IWorkflowJob
{
    /// <summary>What the designer picks as the effect's Target; unique within the host.</summary>
    string Name { get; }

    /// <summary>What the job can end with; a Background state needs an exit for each. <see cref="EffectDef.JobFailed"/> always
    /// exists besides these. Read once, when the catalog is built.</summary>
    IReadOnlyList<string> Outcomes => ["Done"];

    /// <summary>After this the job's cancellation token fires. A job that ignores it keeps its runner loop busy, and may overlap
    /// with its next attempt.</summary>
    TimeSpan TimeLimit => TimeSpan.FromMinutes(15);

    int MaxAttempts => 3;

    /// <summary>An exception means: try again later (after 1, 5, 30, then every 120 minutes), until <see cref="MaxAttempts"/>. Return
    /// <see cref="EffectDef.JobFailed"/> when trying again is pointless.</summary>
    Task<WorkflowJobResult> RunAsync(WorkflowJobContext context, CancellationToken cancellation);
}

/// <param name="Outcome">One of the job's <see cref="IWorkflowJob.Outcomes"/>, or <see cref="EffectDef.JobFailed"/>.</param>
/// <param name="Message">Shown in the Background work list, also to designers: no secrets, no data they may not read.</param>
public sealed record WorkflowJobResult(string Outcome, string? Message = null);

/// <param name="RunId">The same on every attempt.</param>
/// <param name="Attempt">1 for the first.</param>
/// <param name="SubjectType">The class of the workflow's record.</param>
/// <param name="SubjectId">Its key. On a state that does not wait the workflow may have ended, and the record may be gone.</param>
/// <param name="Argument">The effect's Value, its {Member} placeholders filled when the state was entered; "" when none.</param>
/// <param name="Services">A scope of the job's own, disposed when it ends.</param>
public sealed record WorkflowJobContext(Guid RunId, int Attempt, Type SubjectType, Guid SubjectId, string Argument, IServiceProvider Services);

/// <summary>The host's registered jobs by name, shared by the runner, the validator and the designer. Built from DI
/// (<c>IEnumerable&lt;IWorkflowJob&gt;</c>) when first resolved; a job that cannot work throws then.</summary>
public sealed class WorkflowJobCatalog
{
    readonly Dictionary<string, (IWorkflowJob Job, IReadOnlyList<string> Outcomes)> jobs = new(StringComparer.Ordinal);

    public WorkflowJobCatalog(IEnumerable<IWorkflowJob> jobs)
    {
        foreach (var j in jobs)
        {
            if (string.IsNullOrWhiteSpace(j.Name)) throw new ArgumentException($"Workflow job {j.GetType().Name} has no name.");
            string[] outcomes = [.. j.Outcomes.Append(EffectDef.JobFailed).Distinct()];
            if (outcomes.Length < 2 || outcomes.Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException($"Workflow job '{j.Name}' needs at least one outcome besides {EffectDef.JobFailed}, and none without a name.");
            if (j.MaxAttempts < 1 || j.TimeLimit <= TimeSpan.Zero) throw new ArgumentException($"Workflow job '{j.Name}' needs a MaxAttempts and a TimeLimit above zero.");
            if (!this.jobs.TryAdd(j.Name, (j, outcomes)))
                throw new ArgumentException($"Two workflow jobs are named '{j.Name}': {this.jobs[j.Name].Job.GetType().Name} and {j.GetType().Name}.");
        }
    }

    public IReadOnlyList<string> Names => jobs.Keys.Order(StringComparer.Ordinal).ToList();

    public IWorkflowJob? Find(string? name) => jobs.GetValueOrDefault(name ?? "").Job;

    /// <summary>The job's outcomes, <see cref="EffectDef.JobFailed"/> last; null: no such job.</summary>
    public IReadOnlyList<string>? Outcomes(string? name) => jobs.GetValueOrDefault(name ?? "").Outcomes;
}
