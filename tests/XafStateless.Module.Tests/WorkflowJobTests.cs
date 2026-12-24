using DevExpress.ExpressApp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using XafStateless.Demo.Module.BusinessObjects;
using XafStateless.Engine;
using XafStateless.Module.BusinessObjects;
using XafStateless.Module.Services;

namespace XafStateless.Module.Tests;

/// <summary>Background work (CARD-3680): Start job effects, Background states and the runner, on a real database.</summary>
public class WorkflowJobTests : IClassFixture<TestDb>
{
    const string Table = "WorkflowJobRuns";
    readonly TestDb db;
    readonly Clock clock = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
    readonly ImportJob job = new();
    readonly Spaces spaces;
    readonly LogLines log = new();
    readonly ServiceProvider services;
    readonly WorkflowRuntime rt;
    readonly WorkflowJobRunner runner;

    public WorkflowJobTests(TestDb db)
    {
        this.db = db;
        spaces = new(db.NewObjectSpace);
        services = Services(job);
        (rt, runner) = (services.GetRequiredService<WorkflowRuntime>(), services.GetRequiredService<WorkflowJobRunner>());
        using var ctx = db.NewDbContext();   // the runner takes any due row: leave none of an earlier test
        ctx.Database.ExecuteSqlRaw($"UPDATE [{Table}] SET DueUtc = NULL");
    }

    ServiceProvider Services(params IWorkflowJob[] jobs)
    {
        var s = new ServiceCollection();
        s.AddSingleton<TimeProvider>(clock);
        s.AddSingleton<INonSecuredObjectSpaceFactory>(spaces);
        s.AddSingleton<ILogger<WorkflowJobRunner>>(log);
        s.AddScoped<Probe>();
        foreach (var j in jobs) s.AddSingleton(j);
        s.AddXafStateless();
        return s.BuildServiceProvider();
    }

    sealed class Probe : IDisposable
    {
        public bool Disposed;
        public void Dispose() => Disposed = true;
    }

    sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    sealed class Spaces(Func<IObjectSpace> make) : INonSecuredObjectSpaceFactory
    {
        public Func<IObjectSpace> Make = make;
        public IObjectSpace CreateNonSecuredObjectSpace(Type objectType) => Make();
    }

    sealed class LogLines : ILogger<WorkflowJobRunner>
    {
        public readonly List<(LogLevel Level, string Text)> Lines = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format)
        { lock (Lines) Lines.Add((level, $"{format(state, ex)} {ex?.Message}")); }
    }

    /// <summary>"import": Done or Rejected; what it does is per test.</summary>
    sealed class ImportJob : IWorkflowJob
    {
        public string Name { get; init; } = "import";
        public IReadOnlyList<string> Outcomes { get; init; } = ["Done", "Rejected"];
        public TimeSpan TimeLimit { get; init; } = TimeSpan.FromMinutes(15);
        public int MaxAttempts { get; init; } = 3;
        public readonly List<WorkflowJobContext> Calls = [];
        public Func<WorkflowJobContext, CancellationToken, Task<WorkflowJobResult>> Do = (_, _) => Task.FromResult(new WorkflowJobResult("Done", "12 rows"));
        public Task<WorkflowJobResult> RunAsync(WorkflowJobContext context, CancellationToken cancellation)
        {
            lock (Calls) Calls.Add(context);
            return Do(context, cancellation);
        }
    }

    /// <summary>A job that waits until the test ends it, one answer per attempt.</summary>
    static (ImportJob Job, List<(TaskCompletionSource Started, TaskCompletionSource<WorkflowJobResult> Answer)> Attempts) Hanging(int maxAttempts)
    {
        var attempts = Enumerable.Range(0, 2).Select(_ => (new TaskCompletionSource(), new TaskCompletionSource<WorkflowJobResult>())).ToList();
        var next = -1;
        return (new() { MaxAttempts = maxAttempts, Do = (_, _) =>
        {
            var (started, answer) = attempts[Interlocked.Increment(ref next)];
            started.SetResult();
            return answer.Task;
        } }, attempts);
    }

    static StateDef Importing(params EffectDef[] more) =>
        new("importing", "Importing", StateKind.Background, OnEntry: [.. more, new(EffectKind.StartJob, "import", "file {Title}")]);

    /// <summary>draft -Import-> importing, which leaves by Done (sets Ordered), Rejected or Failed.</summary>
    static WorkflowDef Waiting(StateDef? done = null) => new($"job-{Guid.NewGuid():N}", 1, "draft",
        [
            new("draft", "Draft", StateKind.Manual),
            Importing(),
            done ?? new("done", "Done", StateKind.Final, OnEntry: [new(EffectKind.SetField, "Ordered", "true")]),
            new("rejected", "Rejected", StateKind.Final),
            new("failed", "Failed", StateKind.Manual),
            .. done is null ? Array.Empty<StateDef>() : [new StateDef("end", "End", StateKind.Final)],
        ],
        [
            new("draft", "Import", "importing"),
            new("importing", "Done", "done"), new("importing", "Rejected", "rejected"), new("importing", "Failed", "failed"),
            new("failed", "Retry", "importing"),
            .. done is null ? Array.Empty<TransitionDef>() : [new TransitionDef("done", "Finish", "end")],
        ]);

    /// <summary>draft -Import-> done, which starts the job and does not wait.</summary>
    static WorkflowDef NotWaiting() => new($"job-{Guid.NewGuid():N}", 1, "draft",
        [new("draft", "Draft", StateKind.Manual), new("done", "Done", StateKind.Manual, OnEntry: [new(EffectKind.StartJob, "import", "")]), new("end", "End", StateKind.Final)],
        [new("draft", "Import", "done"), new("done", "Close", "end")]);

    WorkflowCaller Alice() => db.Caller("alice");
    static void Ok(RunResult r) => Assert.True(r.Ok, r.Message);
    RunResult Fire(Guid id, string trigger) => rt.Fire(Alice(), typeof(PurchaseRequest), id, trigger);

    /// <summary>A request whose workflow <paramref name="def"/> was started and, by Import, asked for the job.</summary>
    Guid Imported(WorkflowDef def)
    {
        using var os = db.NewObjectSpace();
        var d = DefinitionMapper.ToDraft(os, def, typeof(PurchaseRequest).FullName!);
        os.CommitChanges();
        var r = services.GetRequiredService<DefinitionService>().Publish(os, d, "tester", []);
        Assert.True(r.Ok, string.Join("; ", r.Messages));
        var pr = os.CreateObject<PurchaseRequest>();
        pr.Title = "prices.csv";
        os.CommitChanges();
        Ok(rt.Start(Alice(), typeof(PurchaseRequest), pr.ID, def.Name));
        Ok(Fire(pr.ID, "Import"));
        return pr.ID;
    }

    PurchaseRequest Load(Guid id) => db.NewObjectSpace().GetObjectByKey<PurchaseRequest>(id);
    string State(Guid id) => Load(id).Workflow!.StateKey;

    /// <summary>The request's rows, oldest first.</summary>
    List<WorkflowJobRun> Rows(Guid id) =>
        db.NewObjectSpace().GetObjectsQuery<WorkflowJobRun>().Where(r => r.Instance!.SubjectId == id).OrderBy(r => r.CreatedUtc).ToList();
    WorkflowJobRun Row(Guid id) => Assert.Single(Rows(id));

    void Later(double minutes) => clock.Now = clock.Now.AddMinutes(minutes);

    [Fact] public async Task The_workflow_waits_and_leaves_by_the_outcome()
    {
        var id = Imported(Waiting());
        var row = Row(id);
        Assert.Equal(("importing", row.ID), (State(id), Load(id).Workflow!.JobRunId!.Value));
        Assert.Equal((JobRunState.Pending, "import", "file {Title}", "prices.csv", true), (row.State, row.Job, row.Argument, row.Subject, row.WorkflowWaits));
        Assert.Empty(rt.Available(Alice(), typeof(PurchaseRequest), id));
        Assert.Contains("leaves when its background work ends", Fire(id, "Done").Message);

        using (var os = db.NewObjectSpace())   // the job gets the values of the moment the state was entered
        {
            os.GetObjectByKey<PurchaseRequest>(id).Title = "changed";
            os.CommitChanges();
        }
        Assert.True(await runner.RunNextAsync());

        var call = Assert.Single(job.Calls);
        Assert.Equal((row.ID, 1, typeof(PurchaseRequest), id, "file prices.csv"), (call.RunId, call.Attempt, call.SubjectType, call.SubjectId, call.Argument));
        Assert.Equal(("done", true, null), (State(id), Load(id).Ordered, Load(id).Workflow!.JobRunId));
        row = Row(id);
        Assert.Equal((JobRunState.Done, "Done", "12 rows", null, clock.Now.UtcDateTime), (row.State, row.Outcome, row.Message, row.DueUtc, row.FinishedUtc));
        Assert.False(await runner.RunNextAsync());
    }

    [Fact] public async Task Another_outcome_takes_its_own_exit_and_a_returned_Failed_is_not_tried_again()
    {
        job.Do = (_, _) => Task.FromResult(new WorkflowJobResult("Rejected"));
        var rejected = Imported(Waiting());
        Assert.True(await runner.RunNextAsync());
        Assert.Equal("rejected", State(rejected));

        job.Do = (_, _) => Task.FromResult(new WorkflowJobResult(EffectDef.JobFailed, "the file is empty"));
        var failed = Imported(Waiting());
        Assert.True(await runner.RunNextAsync());
        Assert.Equal(("failed", JobRunState.Failed, 1, "the file is empty"), (State(failed), Row(failed).State, Row(failed).Attempts, Row(failed).Message));
    }

    [Fact] public async Task On_another_kind_of_state_the_workflow_continues_at_once_and_failed_work_can_be_tried_again()
    {
        job.Do = (_, _) => throw new InvalidOperationException("secret@example.com refused");
        var id = Imported(NotWaiting());
        Ok(Fire(id, "Close"));   // before the job ran
        Assert.Null(Load(id).Workflow!.JobRunId);

        foreach (var pause in new[] { 1, 5 })
        {
            Assert.True(await runner.RunNextAsync());
            Assert.Equal(JobRunState.Pending, Row(id).State);
            Later(pause - 0.1);
            Assert.False(await runner.RunNextAsync());
            Later(0.1);
        }
        Assert.Contains("only failed", runner.TryAgain(Alice(), Row(id).ID).Message);
        Assert.True(await runner.RunNextAsync());
        var row = Row(id);
        Assert.Equal((JobRunState.Failed, "Failed", 3, null), (row.State, row.Outcome, row.Attempts, row.DueUtc));
        Assert.Contains("InvalidOperationException", row.Message);
        Assert.DoesNotContain("secret", row.Message);
        Assert.Contains(log.Lines, l => l.Text.Contains("secret@example.com") && l.Text.Contains(row.ID.ToString()));

        job.Do = (_, _) => Task.FromResult(new WorkflowJobResult("Done"));
        Ok(runner.TryAgain(Alice(), row.ID));
        Assert.True(await runner.RunNextAsync());
        Assert.Equal((JobRunState.Done, 1, "end"), (Row(id).State, Row(id).Attempts, State(id)));
        Assert.Single(job.Calls.Select(c => c.RunId).Distinct());
    }

    [Fact] public async Task After_the_last_attempt_the_workflow_leaves_by_Failed_and_that_work_is_not_tried_again()
    {
        job.Do = (_, _) => throw new TimeoutException();
        var id = Imported(Waiting());
        for (var i = 0; i < 3; i++) { Assert.True(await runner.RunNextAsync()); Later(30); }
        Assert.Equal("failed", State(id));
        Assert.Contains("already continued", runner.TryAgain(Alice(), Row(id).ID).Message);
        Assert.False(await runner.RunNextAsync());
    }

    [Fact] public async Task Runners_side_by_side_run_the_work_once()
    {
        job.Do = async (_, _) => { await Task.Delay(300); return new("Done"); };
        var id = Imported(Waiting());
        var took = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => runner.RunNextAsync())));
        Assert.Single(took, t => t);
        Assert.Single(job.Calls);
        Assert.Equal(("done", 1), (State(id), Row(id).Attempts));
    }

    /// <summary>The runner dies between the job's end and the save of its result: the row waits for its time limit, then the job
    /// runs again with the same RunId.</summary>
    [Fact] public async Task A_crash_before_the_result_is_saved_runs_the_job_again()
    {
        var id = Imported(Waiting());
        job.Do = (_, _) => { spaces.Make = () => throw new IOException("crash"); return Task.FromResult(new WorkflowJobResult("Done")); };
        await Assert.ThrowsAsync<IOException>(() => runner.RunNextAsync());
        spaces.Make = db.NewObjectSpace;
        Assert.Equal((JobRunState.Pending, 1), (Row(id).State, Row(id).Attempts));

        Later(15.9);
        Assert.False(await runner.RunNextAsync());
        Later(0.2);
        job.Do = (_, _) => Task.FromResult(new WorkflowJobResult("Done"));
        Assert.True(await runner.RunNextAsync());
        Assert.Equal([1, 2], job.Calls.Select(c => c.Attempt));
        Assert.Single(job.Calls.Select(c => c.RunId).Distinct());
        Assert.Equal("done", State(id));
    }

    [Fact] public async Task A_crash_on_the_last_attempt_ends_as_Failed_without_another_run()
    {
        var id = Imported(Waiting());
        job.Do = (_, _) => { spaces.Make = () => throw new IOException("crash"); return Task.FromResult(new WorkflowJobResult("Done")); };
        for (var i = 0; i < 3; i++)
        {
            await Assert.ThrowsAsync<IOException>(() => runner.RunNextAsync());
            spaces.Make = db.NewObjectSpace;
            Later(17);
        }
        Assert.True(await runner.RunNextAsync());
        Assert.Equal(3, job.Calls.Count);
        Assert.Equal("failed", State(id));
        Assert.Contains("no result after 3 attempts", Row(id).Message);
    }

    /// <summary>The runner dies after the result is saved, before the workflow continues.</summary>
    [Fact] public async Task A_crash_after_the_result_is_saved_only_continues_the_workflow()
    {
        var id = Imported(Waiting());
        await CrashBeforeContinuing();
        Assert.Equal(("importing", JobRunState.Done), (State(id), Row(id).State));

        Later(1);
        Assert.True(await runner.RunNextAsync());
        Assert.Equal("done", State(id));
        Assert.Single(job.Calls);
        Assert.Null(Row(id).DueUtc);
    }

    [Fact] public async Task A_refused_next_state_is_tried_again_without_repeating_the_work()
    {
        var id = Imported(Waiting(new("done", "Check", StateKind.Task, TaskRole: "@Buyer")));   // no Buyer: nobody could decide it
        Assert.True(await runner.RunNextAsync());
        Assert.Equal(("importing", JobRunState.Done, clock.Now.UtcDateTime.AddMinutes(1)), (State(id), Row(id).State, Row(id).DueUtc));
        Assert.Contains(log.Lines, l => l.Level == LogLevel.Warning && l.Text.Contains("Buyer"));
        Assert.False(await runner.RunNextAsync());

        using (var os = db.NewObjectSpace())
        {
            var buyer = os.CreateObject<ApplicationUser>();
            (buyer.UserName, buyer.IsActive) = ($"buyer-{Guid.NewGuid():N}", true);
            os.GetObjectByKey<PurchaseRequest>(id).Buyer = buyer;
            os.CommitChanges();
        }
        Later(1);
        Assert.True(await runner.RunNextAsync());
        Assert.Equal("done", State(id));
        Assert.Single(job.Calls);
    }

    /// <summary>A job that ignores its cancellation: another runner takes the row after the time limit, and the first result no longer counts.</summary>
    [Fact] public async Task A_late_result_is_ignored()
    {
        var id = Imported(Waiting());
        var (first, started) = (new TaskCompletionSource<WorkflowJobResult>(), new TaskCompletionSource());
        job.Do = (c, _) => { if (c.Attempt > 1) return Task.FromResult(new WorkflowJobResult("Rejected")); started.SetResult(); return first.Task; };
        var slow = Task.Run(() => runner.RunNextAsync());
        await started.Task;
        Later(17);
        Assert.True(await runner.RunNextAsync());
        first.SetResult(new("Done"));
        Assert.True(await slow);
        Assert.Equal(("rejected", "Rejected", 2), (State(id), Row(id).Outcome, Row(id).Attempts));
        Assert.Contains(log.Lines, l => l.Text.Contains("too late"));
    }

    /// <summary>The attempts count from 1 again after Try again: a result from before it must not pass for one of the new attempt.</summary>
    [Fact] public async Task A_result_from_before_Try_again_is_ignored()
    {
        var id = Imported(NotWaiting());
        var (hanging, attempts) = Hanging(1);
        using var other = Services(hanging);
        var r = other.GetRequiredService<WorkflowJobRunner>();
        var old = Task.Run(() => r.RunNextAsync());
        await attempts[0].Started.Task;
        Later(17);
        Assert.True(await r.RunNextAsync());   // gives up on it
        Assert.Equal(JobRunState.Failed, Row(id).State);
        Ok(r.TryAgain(Alice(), Row(id).ID));
        var current = Task.Run(() => r.RunNextAsync());
        await attempts[1].Started.Task;

        attempts[0].Answer.SetResult(new("Rejected", "old"));
        await old;
        Assert.Equal((JobRunState.Pending, 1), (Row(id).State, Row(id).Attempts));
        attempts[1].Answer.SetResult(new("Done", "new"));
        await current;
        Assert.Equal((JobRunState.Done, "new"), (Row(id).State, Row(id).Message));
    }

    /// <summary>Between a runner's look at the row and its save, another one runs the work and somebody deletes the row.</summary>
    [Fact] public async Task Work_that_was_done_and_deleted_meanwhile_is_not_run_again()
    {
        var id = Imported(NotWaiting());
        var row = Row(id).ID;
        spaces.Make = () =>
        {
            var os = db.NewObjectSpace();
            os.Committing += (_, _) =>
            {
                spaces.Make = db.NewObjectSpace;
                if (job.Calls.Count > 0) return;
                Assert.True(Task.Run(() => runner.RunNextAsync()).GetAwaiter().GetResult());
                using var delete = db.NewObjectSpace();
                delete.Delete(delete.GetObjectByKey<WorkflowJobRun>(row));
                delete.CommitChanges();
            };
            return os;
        };
        Assert.False(await runner.RunNextAsync());
        Assert.Single(job.Calls);
    }

    /// <summary>While one runner continues a workflow whose work had ended, the others take the work behind it.</summary>
    [Fact] public async Task A_workflow_that_is_being_continued_does_not_hold_up_other_work()
    {
        var first = Imported(Waiting());
        await CrashBeforeContinuing();
        Later(2);
        var second = Imported(Waiting());
        Guid? meanwhile = null;
        spaces.Make = () =>
        {
            var os = db.NewObjectSpace();
            os.Committing += (_, _) =>
            {
                if (meanwhile != null || !os.ModifiedObjects.OfType<WorkflowInstance>().Any()) return;
                spaces.Make = db.NewObjectSpace;
                meanwhile = Guid.Empty;
                Task.Run(() => runner.RunNextAsync()).GetAwaiter().GetResult();
                meanwhile = job.Calls[^1].SubjectId;
            };
            return os;
        };
        Assert.True(await runner.RunNextAsync());
        Assert.Equal((second, "done", "done"), (meanwhile, State(first), State(second)));
        Assert.Equal(2, job.Calls.Count);
    }

    /// <summary>Runs the next work with a process that is gone right after the result is saved.</summary>
    async Task CrashBeforeContinuing()
    {
        var saves = 0;
        spaces.Make = () =>   // the runner's saves: take, result, then the workflow's
        {
            var os = db.NewObjectSpace();
            os.Committing += (_, _) => { if (++saves > 2) throw new IOException("crash"); };
            return os;
        };
        await Assert.ThrowsAnyAsync<Exception>(() => runner.RunNextAsync());
        spaces.Make = db.NewObjectSpace;
    }

    [Fact] public async Task A_background_state_can_be_where_the_workflow_starts_or_follow_a_decision()
    {
        WorkflowDef Starting(string key, params StateDef[] more) => new($"job-{Guid.NewGuid():N}", 1, key,
            [.. more, Importing(), new("done", "Done", StateKind.Final)],
            [.. more.Select(s => new TransitionDef(s.Key, "Go", "importing")), new("importing", "Done", "done"), new("importing", "Rejected", "done"), new("importing", "Failed", "done")]);
        foreach (var def in new[] { Starting("importing"), Starting("decide", new StateDef("decide", "Decide", StateKind.Decision)) })
        {
            Guid id;
            using (var os = db.NewObjectSpace())
            {
                var d = DefinitionMapper.ToDraft(os, def, typeof(PurchaseRequest).FullName!);
                os.CommitChanges();
                var r = services.GetRequiredService<DefinitionService>().Publish(os, d, "tester", []);
                Assert.True(r.Ok, string.Join("; ", r.Messages));
                var pr = os.CreateObject<PurchaseRequest>();
                os.CommitChanges();
                id = pr.ID;
            }
            Ok(rt.Start(Alice(), typeof(PurchaseRequest), id, def.Name));
            Assert.Equal(Row(id).ID, Load(id).Workflow!.JobRunId);
            Assert.True(await runner.RunNextAsync());
            Assert.Equal("done", State(id));
        }
    }

    [Fact] public async Task The_field_locks_of_the_state_hold_for_the_job()
    {
        var def = Waiting();
        def = def with { States = def.States.Select(s => s.Key == "importing" ? s with { Locked = ["Amount"] } : s).ToList() };
        var id = Imported(def);
        Exception? refused = null;
        job.Do = (c, _) =>
        {
            using var os = db.NewObjectSpace();
            os.GetObjectByKey<PurchaseRequest>(c.SubjectId).Amount = 12;
            refused = Record.Exception(os.CommitChanges);
            return Task.FromResult<WorkflowJobResult>(null!);   // and no result is a failed attempt
        };
        Assert.True(await runner.RunNextAsync());
        Assert.Contains("Amount", refused?.Message);
        Assert.Equal((JobRunState.Pending, 1, "importing"), (Row(id).State, Row(id).Attempts, State(id)));
    }

    [Fact] public async Task A_second_visit_under_a_stopped_clock_waits_for_its_own_work()
    {
        job.Do = (_, _) => Task.FromResult(new WorkflowJobResult(EffectDef.JobFailed));
        var id = Imported(Waiting());
        Assert.True(await runner.RunNextAsync());
        Ok(Fire(id, "Retry"));
        var rows = Rows(id);
        Assert.Equal(2, rows.Count);
        var current = rows.Single(r => r.State == JobRunState.Pending);
        Assert.Equal(current.ID, Load(id).Workflow!.JobRunId);
        Assert.Equal(WorkflowRuntime.NotWaiting, rt.LeaveBackground(db.NewObjectSpace, rows.Single(r => r != current).ID).Message);
        job.Do = (_, _) => Task.FromResult(new WorkflowJobResult("Done"));
        Assert.True(await runner.RunNextAsync());
        Assert.Equal("done", State(id));
    }

    [Fact] public async Task An_unknown_outcome_or_an_unregistered_job_ends_as_Failed()
    {
        job.Do = (_, _) => Task.FromResult(new WorkflowJobResult("Perhaps", "half"));
        var id = Imported(Waiting());
        Assert.True(await runner.RunNextAsync());
        Assert.Equal("failed", State(id));
        Assert.Contains("'Perhaps'", Row(id).Message);

        id = Imported(Waiting());   // a later version of the host: a new outcome this definition has no exit for
        using (var later = Services(new ImportJob { Outcomes = ["Done", "Rejected", "Partly"], Do = (_, _) => Task.FromResult(new WorkflowJobResult("Partly")) }))
            Assert.True(await later.GetRequiredService<WorkflowJobRunner>().RunNextAsync());
        Assert.Equal("failed", State(id));

        id = Imported(Waiting());   // and one without the job
        using (var without = Services()) Assert.True(await without.GetRequiredService<WorkflowJobRunner>().RunNextAsync());
        Assert.Equal(("failed", 0), (State(id), Row(id).Attempts));
        Assert.Contains("not registered", Row(id).Message);
    }

    [Fact] public async Task Stopping_the_host_gives_the_attempt_back()
    {
        var id = Imported(Waiting());
        using var stop = new CancellationTokenSource();
        job.Do = async (_, c) => { stop.Cancel(); await Task.Delay(Timeout.Infinite, c); return new("Done"); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunNextAsync(stop.Token));
        Assert.Equal((JobRunState.Pending, 0, clock.Now.UtcDateTime), (Row(id).State, Row(id).Attempts, Row(id).DueUtc));
        job.Do = (_, _) => Task.FromResult(new WorkflowJobResult("Done"));
        Assert.True(await runner.RunNextAsync());
        Assert.Equal("done", State(id));
    }

    [Fact] public async Task The_time_limit_cancels_the_job()
    {
        var id = Imported(Waiting());
        var slow = new ImportJob { TimeLimit = TimeSpan.FromMilliseconds(100), MaxAttempts = 1, Do = async (_, c) => { await Task.Delay(Timeout.Infinite, c); return new("Done"); } };
        using var other = Services(slow);
        Assert.True(await other.GetRequiredService<WorkflowJobRunner>().RunNextAsync());
        Assert.Equal("failed", State(id));
        Assert.Contains("took longer than", Row(id).Message);
    }

    [Fact] public async Task The_job_gets_a_scope_of_its_own_and_runs_without_the_runtimes_write_permit()
    {
        var id = Imported(Waiting());
        var row = Row(id).ID;
        Exception? refused = null;
        Probe? probe = null;
        job.Do = (c, _) =>
        {
            probe = c.Services.GetRequiredService<Probe>();
            using var os = c.Services.GetRequiredService<INonSecuredObjectSpaceFactory>().CreateNonSecuredObjectSpace(typeof(PurchaseRequest));
            os.GetObjectByKey<PurchaseRequest>(c.SubjectId).Amount = 12;
            os.CommitChanges();
            os.GetObjectByKey<WorkflowJobRun>(row).Outcome = "Rejected";
            refused = Record.Exception(os.CommitChanges);
            return Task.FromResult(new WorkflowJobResult("Done"));
        };
        Assert.True(await runner.RunNextAsync());
        Assert.Contains("written by the workflow runtime only", refused?.Message);
        Assert.True(probe!.Disposed);
        Assert.Equal(("done", 12m), (State(id), Load(id).Amount));
    }

    [Fact] public async Task Only_the_runtime_writes_background_work_and_unfinished_work_cannot_be_deleted()
    {
        var id = Imported(Waiting());
        var row = Row(id).ID;
        string Refused(Action<IObjectSpace> change)
        {
            using var os = db.NewObjectSpace();
            change(os);
            return Assert.ThrowsAny<Exception>(os.CommitChanges).Message;
        }
        Assert.Contains("runtime only", Refused(os => os.CreateObject<WorkflowJobRun>()));
        Assert.Contains("runtime only", Refused(os => os.GetObjectByKey<WorkflowJobRun>(row).DueUtc = null));
        Assert.Contains("runtime only", Refused(os =>
        {
            var r = os.GetObjectByKey<WorkflowJobRun>(row);
            _ = r.Instance;   // loaded first: EF ignores clearing a reference it has not loaded
            r.Instance = null;
        }));
        Assert.Contains("only through the workflow", Refused(os => os.GetObjectByKey<PurchaseRequest>(id).Workflow!.JobRunId = null));
        Assert.Contains("cannot be deleted", Refused(os => os.Delete(os.GetObjectByKey<WorkflowJobRun>(row))));
        Assert.Contains("cannot be deleted", Refused(os =>
        {
            var r = os.GetObjectByKey<WorkflowJobRun>(row);
            os.Delete(r);
            r.DueUtc = null;   // judged by the database, not by what the space says
        }));

        Assert.True(await runner.RunNextAsync());
        using var done = db.NewObjectSpace();
        done.Delete(done.GetObjectByKey<WorkflowJobRun>(row));
        done.CommitChanges();
        Assert.Empty(Rows(id));
    }

    [Fact] public void Publish_refuses_what_the_job_does_not_fit()
    {
        using var os = db.NewObjectSpace();
        var svc = services.GetRequiredService<DefinitionService>();
        IReadOnlyList<string> Check(WorkflowDef def) => svc.Validate(os, DefinitionMapper.ToDraft(os, def, typeof(PurchaseRequest).FullName!), []).Messages;
        var good = Waiting();
        Assert.Empty(Check(good));
        Assert.Contains(Check(good with { Transitions = good.Transitions.Where(t => t.Trigger != "Failed").ToList() }), m => m.Contains("no exit for the outcome 'Failed'"));
        WorkflowDef With(EffectDef e) => good with { States = good.States.Select(s => s.Key == "importing" ? s with { OnEntry = [e] } : s).ToList() };
        Assert.Contains(Check(With(new(EffectKind.StartJob, "nope", ""))), m => m.Contains("job 'nope' is not registered"));
        Assert.Contains(Check(With(new(EffectKind.StartJob, "import", "{Nope}"))), m => m.Contains("'{Nope}'"));
        Assert.Contains(Check(With(new(EffectKind.StartJob, "import", "{SortKey}"))), m => m.Contains("cannot be read by a workflow"));

        var draft = DefinitionMapper.ToDraft(os, good, typeof(PurchaseRequest).FullName!);
        var (steps, error) = svc.DryRun(os, draft, [], ["Import", "Rejected"], new HashSet<string>());
        Assert.Null(error);
        Assert.Equal("rejected", steps[^1].To);
    }

    [Fact] public void The_designer_picks_the_job_and_gets_exits_named_after_its_outcomes()
    {
        using var os = db.NewObjectSpace();
        var jobs = services.GetRequiredService<WorkflowJobCatalog>();
        var d = DefinitionMapper.ToDraft(os, new($"edit-{Guid.NewGuid():N}", 1, "importing", [Importing(), new("end", "End", StateKind.Final)], []), typeof(PurchaseRequest).FullName!);
        var (from, to) = (d.States.Single(s => s.Key == "importing"), d.States.Single(s => s.Key == "end"));
        Assert.Equal(["import"], ((IStringLookupSource)from.Effects.Single()).LookupValues(nameof(WorkflowEffect.Target), new HostLookups(() => [], () => ["log"], () => jobs.Names, _ => null)));
        Assert.Equal(["Done", "Rejected", "Failed", "Next"], Enumerable.Range(0, 4).Select(_ => DefinitionEdit.Connect(os, d, from, to, jobs).Trigger));
        Assert.Equal("Next 2", DefinitionEdit.Connect(os, d, from, to).Trigger);
    }

    [Fact] public void The_catalog_refuses_a_job_that_cannot_work()
    {
        string Refused(params IWorkflowJob[] jobs) => Assert.Throws<ArgumentException>(() => new WorkflowJobCatalog(jobs)).Message;
        Assert.Contains("has no name", Refused(new ImportJob { Name = " " }));
        Assert.Contains("named 'import'", Refused(new ImportJob(), new ImportJob()));
        Assert.Contains("outcome", Refused(new ImportJob { Outcomes = [] }));
        Assert.Contains("outcome", Refused(new ImportJob { Outcomes = ["Done", ""] }));
        Assert.Contains("above zero", Refused(new ImportJob { MaxAttempts = 0 }));
        Assert.Contains("above zero", Refused(new ImportJob { TimeLimit = TimeSpan.Zero }));
        var catalog = new WorkflowJobCatalog([new ImportJob()]);
        Assert.Equal(["Done", "Rejected", "Failed"], catalog.Outcomes("import"));
        Assert.Null(catalog.Outcomes(null));
        Assert.Null(catalog.Find("nope"));
    }
}
