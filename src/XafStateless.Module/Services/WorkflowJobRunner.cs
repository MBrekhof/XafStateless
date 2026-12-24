using DevExpress.ExpressApp;
using DevExpress.ExpressApp.EFCore;
using DevExpress.ExpressApp.Security;
using DevExpress.Persistent.Base;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using XafStateless.Engine;
using XafStateless.Module.BusinessObjects;

namespace XafStateless.Module.Services;

/// <summary>
/// Runs the work Start job effects and sends the mails Send email effects asked for (CARD-3680). Singleton; the host calls <see cref="RunNextAsync"/> in one or more loops,
/// on one or more nodes. A row is taken by saving attempt + 1 and a new <see cref="WorkflowJobRun.DueUtc"/> (the optimistic lock
/// lets one runner win), run outside any transaction, and its result saved only while the row is still taken by that attempt. For a
/// Background state the workflow then continues in a save of its own; a crash or refusal there repeats only that save, never the work.
/// </summary>
public sealed class WorkflowJobRunner(WorkflowRuntime runtime, WorkflowJobCatalog jobs, DefinitionStore store, IServiceScopeFactory scopes,
    TimeProvider clock, IWorkflowMail? mail = null, ILogger<WorkflowJobRunner>? log = null)
{
    /// <summary>Test seam: signs a recipient in and opens an object space with their permissions.</summary>
    internal Func<IServiceProvider, ISecurityUser, Type, IObjectSpace> SignIn { get; set; } = WorkflowMailJob.SignIn;

    IWorkflowJob? JobOf(WorkflowJobRun run) => run.Target == null ? jobs.Find(run.Job) : mail == null ? null : new WorkflowMailJob(mail, SignIn);

    /// <summary>The shadow column of <see cref="WorkflowJobRun"/> (declared by <c>ConfigureXafStateless</c>) with the argument its
    /// placeholders filled, or a mail's snapshot of the values and the address: no XAF member, so no view, criteria or Web API reaches it. Not for Middle Tier hosts.</summary>
    public const string ArgumentColumn = "Filled";

    /// <summary>After the time limit a row waits this long before another runner may take it.</summary>
    static readonly TimeSpan Slack = TimeSpan.FromMinutes(1);
    /// <summary>Before a workflow that did not continue (refused, or a crash) is looked at again.</summary>
    static readonly TimeSpan Refused = TimeSpan.FromMinutes(1);
    /// <summary>After the first, second, third failed attempt; the last one repeats.</summary>
    static readonly TimeSpan[] Pauses = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(120)];

    DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>A taken row. <see cref="Job"/> null: its result is saved already, only the workflow must continue.
    /// <see cref="Until"/>: the DueUtc this attempt gave the row, which tells it from every other attempt, also after Try again.</summary>
    sealed record Work(Guid RunId, IWorkflowJob? Job = null, int Attempt = 0, DateTime? Until = null, Type? SubjectType = null, Guid SubjectId = default, string Argument = "");

    /// <summary>Takes one piece of due work, runs it and continues its workflow; false when nothing was due. What a job throws is
    /// recorded and logged, not thrown. The database failing is thrown: the host's loop logs it and pauses. When
    /// <paramref name="cancellation"/> stops a running job, the row is due again at once, without losing an attempt.</summary>
    public async Task<bool> RunNextAsync(CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        await using var scope = scopes.CreateAsyncScope();
        IObjectSpace Space() => scope.ServiceProvider.GetRequiredService<INonSecuredObjectSpaceFactory>().CreateNonSecuredObjectSpace(typeof(WorkflowJobRun));

        if (Take(Space) is not { } work) return false;
        if (work.Job == null || await Run(Space, work, work.Job, cancellation)) Continue(Space, work.RunId);
        return true;
    }

    /// <summary>The next due row, taken; null when none is due.</summary>
    Work? Take(Func<IObjectSpace> space)
    {
        while (true)
        {
            var now = Now;
            Guid? next;
            using (var os = space())
                next = os.GetObjectsQuery<WorkflowJobRun>().Where(r => r.DueUtc != null && r.DueUtc <= now).OrderBy(r => r.DueUtc).Select(r => (Guid?)r.ID).FirstOrDefault();
            if (next is not { } id) return null;

            Work? work = null;
            var taken = Change(space, id, (os, run) =>
            {
                if (run.DueUtc is not { } due || due > now) return false;   // another runner took it: look for the next one
                work = new(id);
                if (run.State != JobRunState.Pending)
                {
                    run.DueUtc = now + Refused;
                    return true;
                }
                var job = JobOf(run);
                var type = os.TypesInfo.FindTypeInfo(run.Instance?.SubjectType ?? "")?.Type;
                if ((job == null && run.Target != null ? "this application does not send mail"
                     : job == null ? $"the job '{run.Job}' is not registered in this application"
                     : type == null ? "the class of the record does not exist in this application"
                     : run.Attempts >= job.MaxAttempts ? $"no result after {run.Attempts} attempts; the last one was interrupted" : null) is { } reason)
                {
                    Finish(os, run, EffectDef.JobFailed, reason);
                    return true;
                }
                (run.Attempts, run.DueUtc) = (run.Attempts + 1, now + job!.TimeLimit + Slack);
                work = new(id, job, run.Attempts, run.DueUtc, type, run.Instance!.SubjectId,
                    (string?)((EFCoreObjectSpace)os).DbContext.Entry(run).Property(ArgumentColumn).CurrentValue ?? "");
                return true;
            });
            if (taken) return work;
        }
    }

    /// <summary>Runs the job and saves how it ended; true when its result is final.</summary>
    async Task<bool> Run(Func<IObjectSpace> space, Work work, IWorkflowJob job, CancellationToken cancellation)
    {
        WorkflowJobResult? result = null;
        var failure = "";
        using var limit = new CancellationTokenSource(job.TimeLimit, clock);
        try
        {
            using var either = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancellation);
            await using var scope = scopes.CreateAsyncScope();
            result = await job.RunAsync(new(work.RunId, work.Attempt, work.SubjectType!, work.SubjectId, work.Argument, scope.ServiceProvider), either.Token)
                     ?? throw new InvalidOperationException("the job returned no result");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Change(space, work.RunId, (_, run) =>
            {
                if (!Current(run, work)) return false;
                (run.Attempts, run.DueUtc) = (run.Attempts - 1, Now);
                return true;
            });
            throw;
        }
        catch (Exception ex)
        {
            log?.LogError(ex, "Workflow job '{Job}' failed: run {RunId}, attempt {Attempt} of {MaxAttempts}", job.Name, work.RunId, work.Attempt, job.MaxAttempts);
            // The text of an exception may hold data the readers of the list may not see: it is in the log only.
            failure = ex is OperationCanceledException && limit.IsCancellationRequested ? $"it took longer than {job.TimeLimit.TotalMinutes:0.#} minutes"
                : $"{ex.GetType().Name}; the application log has the details of run {work.RunId}";
        }

        var final = false;
        var saved = Change(space, work.RunId, (os, run) =>
        {
            if (!Current(run, work)) return false;
            if (final = result != null || work.Attempt >= job.MaxAttempts) Finish(os, run, result?.Outcome ?? EffectDef.JobFailed, result == null ? failure : result.Message);
            else (run.Message, run.DueUtc) = (failure, Now + Pauses[Math.Min(work.Attempt, Pauses.Length) - 1]);
            return true;
        });
        if (!saved) log?.LogWarning("Workflow job '{Job}': the result of run {RunId}, attempt {Attempt} came too late and is ignored", job.Name, work.RunId, work.Attempt);
        return saved && final;
    }

    static bool Current(WorkflowJobRun run, Work work) => run.State == JobRunState.Pending && run.DueUtc == work.Until;

    /// <summary>Writes the end result. An outcome the job does not declare, or without an exit (the job changed after the definition was
    /// published), ends as Failed: the workflow must not get stuck on it. The runner that saves this continues the workflow; the row falls due
    /// again for the case that it does not get there.</summary>
    void Finish(IObjectSpace os, WorkflowJobRun run, string outcome, string? message)
    {
        var waiting = run.Instance is { } instance && instance.JobRunId == run.ID ? instance : null;
        var isMail = run.Target != null;
        if (!isMail && outcome != EffectDef.JobFailed && (jobs.Outcomes(run.Job)?.Contains(outcome) != true
                || (waiting?.Definition is { } d && store.Get(os, d.ID).From(run.StateKey).All(t => t.Trigger != outcome))))
            (outcome, message) = (EffectDef.JobFailed, $"the job ended with '{outcome}', which this workflow does not know. {message}".TrimEnd());
        (run.State, run.Outcome, run.Message, run.FinishedUtc, run.DueUtc) =
            (outcome == EffectDef.JobFailed ? JobRunState.Failed : isMail && outcome == WorkflowMailJob.Skipped ? JobRunState.Skipped : JobRunState.Done, outcome, message, Now, waiting == null ? null : Now + Refused);
    }

    /// <summary>Leaves the Background state by the saved outcome. Refused (the next task has no user, the host's validation) or failed:
    /// again a minute later, as a Wait state would. Over when the workflow no longer waits for the row.</summary>
    void Continue(Func<IObjectSpace> space, Guid runId)
    {
        try
        {
            var result = runtime.LeaveBackground(space, runId);
            if (result.Ok) return;
            if (result.Message != WorkflowRuntime.NotWaiting)
                log?.LogWarning("The workflow could not continue after background work {RunId}: {Reason}", runId, result.Message);
        }
        catch (Exception ex) when (ex is IUserFriendlyException)
        {
            log?.LogWarning("The workflow could not continue after background work {RunId}: {Reason}", runId, ex.Message);
        }
        catch (Exception ex)
        {
            log?.LogError(ex, "The workflow could not continue after background work {RunId}", runId);
        }
        Change(space, runId, (_, run) =>
        {
            if (run.State == JobRunState.Pending || run.DueUtc == null) return false;
            run.DueUtc = run.Instance?.JobRunId == runId ? Now + Refused : null;
            return true;
        });
    }

    /// <summary>The Try again command: a Failed row starts over. Needs Write on it. Not for the work of a Background state: the
    /// workflow has left that state by its Failed exit, and what follows is up to the next state.</summary>
    public RunResult TryAgain(WorkflowCaller c, Guid runId)
    {
        if (PermissionJudge.NeedsJudging(c)
            && !(c is { Secured: EFCoreObjectSpace secured, Security: { } security } && secured.GetObjectByKey<WorkflowJobRun>(runId) is { } row
                 && new PermissionJudge(secured, security).MayWrite(row)))
            return new(false, "trying background work again requires write access to it", []);
        var refusal = "the background work does not exist";
        return Change(c.NewCommandSpace, runId, (_, run) =>
        {
            refusal = run.State != JobRunState.Failed ? "only failed background work can be tried again" : "the workflow has already continued after this work failed";
            if (run.State != JobRunState.Failed || run.WorkflowWaits) return false;
            (run.State, run.Attempts, run.Outcome, run.Message, run.FinishedUtc, run.DueUtc) = (JobRunState.Pending, 0, null, null, null, Now);
            return true;
        }) ? new(true, "The work will be tried again.", []) : new(false, refusal, []);
    }

    /// <summary>One save of one row with the runtime's write permit, read again after a lost race. False: the row is gone or
    /// <paramref name="change"/> declined; nothing is saved then.</summary>
    static bool Change(Func<IObjectSpace> space, Guid id, Func<IObjectSpace, WorkflowJobRun, bool> change)
    {
        for (var attempt = 1; ; attempt++)
            try
            {
                using var os = space();
                using var scope = RuntimeScope.Open((os as EFCoreObjectSpace)?.DbContext ?? throw new NotSupportedException("Workflow jobs need EF Core object spaces."));
                if (os.GetObjectByKey<WorkflowJobRun>(id) is not { } run || !change(os, run)) return false;
                os.CommitChanges();
                return true;
            }
            catch (Exception ex) when (attempt < WorkflowRuntime.MaxAttempts && LostRace.Is(ex)) { }
    }
}
