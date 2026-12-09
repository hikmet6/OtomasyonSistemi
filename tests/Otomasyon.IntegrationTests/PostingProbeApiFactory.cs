using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The API with a probe inside the posting (issue 12, review 10 M-5): a test runs its step after the plan and before the
/// bins are locked, once, e.g. to set a count lock in the narrow window a race would hit. The count lock here lets goods
/// in (<c>Inventory:CountLock:BlocksEntry = false</c>, the other value of the S1 setting), so a line that only puts goods
/// into the locked shelf does not hide what the probe is about.
/// </summary>
public sealed class PostingProbeApiFactory : OtomasyonApiFactory
{
    internal OnceProbe Probe { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Inventory:CountLock:BlocksEntry", "false");
        builder.ConfigureTestServices(services => services.AddSingleton<IPostingProbe>(Probe));
    }
}

/// <summary>Runs the step it is given at the next posting's probe point, then nothing until given another.</summary>
internal sealed class OnceProbe : IPostingProbe
{
    private Func<CancellationToken, Task>? next;

    public void Next(Func<CancellationToken, Task> step) => Volatile.Write(ref next, step);

    public async Task AfterPlanAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref next, null) is { } step)
        {
            await step(cancellationToken);
        }
    }
}
