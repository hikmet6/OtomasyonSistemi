using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Jobs;
using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.Modules.Jobs.Persistence;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>The host with two job types a test controls, a clock it can move and the live signals recorded; the scheduler's loop is off (T2-14).</summary>
public sealed class JobsApiFactory : OtomasyonApiFactory
{
    internal ShiftedClock Clock { get; } = new();

    /// <summary>A job with a setting between 30 and 365, 90 by default.</summary>
    internal FakeJob Job { get; } = new("test.cleaning", new JobSetting("Yaşı", "gün", 30, 365, 90));

    /// <summary>A job without a setting.</summary>
    internal FakeJob Other { get; } = new("test.other", null);

    /// <summary>What another person's request does just before the next save of the module.</summary>
    internal BeltRaceTests.SaveHook Hook { get; } = new();

    internal ConcurrentQueue<LiveSignal> Signals { get; } = new();

    /// <summary>The tokens the names of people were read with.</summary>
    internal ConcurrentQueue<CancellationToken> NameReads { get; } = new();

    internal JobEngine Engine => Services.GetRequiredService<JobEngine>();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(Clock));
            services.Replace(ServiceDescriptor.Singleton<ILiveSignals>(new Recorder(Signals)));
            var directory = services.Last(s => s.ServiceType == typeof(IUserDirectory)).ImplementationType!;
            services.Replace(ServiceDescriptor.Scoped<IUserDirectory>(provider =>
                new Names((IUserDirectory)ActivatorUtilities.CreateInstance(provider, directory), NameReads)));
            services.ConfigureDbContext<JobsDbContext>((_, options) => options.AddInterceptors(Hook));
            services.AddSingleton<IScheduledJob>(Job);
            services.AddSingleton<IScheduledJob>(Other);
        });
    }

    internal async Task<T> JobsAsync<T>(Func<JobsDbContext, Task<T>> work)
    {
        await using var scope = Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<JobsDbContext>());
    }

    /// <summary>No schedules, no history, jobs that end at once, the real time.</summary>
    internal async Task ResetAsync(CancellationToken cancellationToken)
    {
        Clock.Offset = TimeSpan.Zero;
        Hook.Disarm();
        Job.Reset();
        Other.Reset();
        await JobsAsync(async db => await db.Schedules.ExecuteDeleteAsync(cancellationToken) + await db.Runs.ExecuteDeleteAsync(cancellationToken));
        Signals.Clear();
    }

    /// <summary>The lock another process would hold while it runs the job.</summary>
    internal Task<JobLock?> LockAsync(FakeJob job, CancellationToken cancellationToken) =>
        JobLock.TryTakeAsync(Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon")!, job.Definition.Key, cancellationToken);

    private sealed class Names(IUserDirectory directory, ConcurrentQueue<CancellationToken> reads) : IUserDirectory
    {
        public Task<IReadOnlyDictionary<Guid, UserReference>> FindManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default)
        {
            reads.Enqueue(cancellationToken);
            return directory.FindManyAsync(ids, cancellationToken);
        }
    }

    private sealed class Recorder(ConcurrentQueue<LiveSignal> signals) : ILiveSignals
    {
        public void Publish(LiveSignal signal, LivePace pace = LivePace.Normal)
        {
            if (signal.Topic == LiveTopic.Jobs)
            {
                signals.Enqueue(signal);
            }
        }
    }
}

/// <summary>What a job was called with.</summary>
internal sealed record JobCall(int? Setting, DateTimeOffset Now, Func<int, CancellationToken, Task> Progress, CancellationToken Stopping);

/// <summary>A job type that does what the test says.</summary>
internal sealed class FakeJob(string key, JobSetting? setting) : IScheduledJob
{
    public JobDefinition Definition { get; } = new(key, "Deneme işi", "Hiçbir şey silmez.", setting, []);

    public Func<JobCall, Task> Body { get; set; } = _ => Task.CompletedTask;

    public ConcurrentQueue<JobCall> Calls { get; } = new();

    /// <summary>The settings the previews were asked with; a preview counts as many records as its setting says.</summary>
    public ConcurrentQueue<int?> Previews { get; } = new();

    public void Reset()
    {
        Body = _ => Task.CompletedTask;
        Calls.Clear();
        Previews.Clear();
    }

    /// <summary>Holds the next runs until the gate opens or the server stops.</summary>
    public JobGate Hold(int deletedBefore = 0)
    {
        var gate = new JobGate();
        Body = async call =>
        {
            await call.Progress(deletedBefore, call.Stopping);
            gate.Started.TrySetResult();
            await gate.Opened.Task.WaitAsync(call.Stopping);
        };
        return gate;
    }

    public Task<JobPreview> PreviewAsync(int? setting, DateTimeOffset now, CancellationToken cancellationToken)
    {
        Previews.Enqueue(setting);
        return Task.FromResult(new JobPreview(setting ?? 0, null));
    }

    public Task RunAsync(int? setting, DateTimeOffset now, Func<int, CancellationToken, Task> progress, CancellationToken cancellationToken)
    {
        var call = new JobCall(setting, now, progress, cancellationToken);
        Calls.Enqueue(call);
        return Body(call);
    }
}

internal sealed class JobGate
{
    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource Opened { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}
