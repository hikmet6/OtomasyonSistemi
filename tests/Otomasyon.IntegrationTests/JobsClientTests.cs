using System.Reflection;
using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.Web.Ui.Jobs;

namespace Otomasyon.IntegrationTests;

/// <summary>The web client's calls of the scheduled jobs against the real API (T2-14), made by reflection as in <see cref="TransferClientTests"/>.</summary>
public sealed class JobsClientTests(JobsApiFactory factory) : IClassFixture<JobsApiFactory>
{
    [Fact]
    public async Task Every_call_reaches_its_endpoint_and_brings_back_what_it_said()
    {
        var stop = TestContext.Current.CancellationToken;
        using var admin = await factory.SignedInAsAdministratorAsync();
        await factory.ResetAsync(stop);
        var type = Assembly.Load("Otomasyon.Web.Client").GetType("Otomasyon.Web.Client.HttpJobsClient", throwOnError: true)!;
        var client = (IJobsClient)Activator.CreateInstance(type, admin)!;
        var key = factory.Job.Definition.Key;

        Assert.Null((await client.GetJobsAsync()).Value!.Single(j => j.Key == key).RowVersion);
        var saved = (await client.SaveAsync(key, new(true, JobFrequency.Weekly, DayOfWeek.Sunday, null, new TimeOnly(4, 30), 60, null))).Value!;
        Assert.Equal((DayOfWeek.Sunday, new TimeOnly(4, 30), 60), (saved.Weekday, saved.Time, saved.SettingValue));
        Assert.Equal("Ayarlar bu arada değişti. Güncel ayarlara bakıp yeniden deneyin. Pencereyi kapatıp yeniden açın.",
            (await client.SaveAsync(key, new(true, JobFrequency.Daily, null, null, new TimeOnly(3, 0), 60, null))).ErrorText);

        // The fake job counts as many records as its setting says.
        Assert.Equal(45, (await client.GetPreviewAsync(key, 45)).Value!.Count);
        Assert.Equal("Yaşı 30 ile 365 gün arasında olmalı.", (await client.GetPreviewAsync(key, 1)).ErrorText);
        Assert.Equal("Böyle bir zamanlanmış iş yok.", (await client.GetPreviewAsync("yok", null)).ErrorText);

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(JobRunStatus.Running, (await client.RunAsync(key, new(saved.RowVersion))).Value!.Status);
            await factory.Engine.RunningAsync().WaitAsync(TimeSpan.FromSeconds(30), stop);
        }

        var first = (await client.GetRunsAsync(key, null, 2)).Value!;
        Assert.Equal(2, first.Items.Count);
        var last = (await client.GetRunsAsync(key, first.Next, 2)).Value!;
        Assert.Single(last.Items);
        Assert.Null(last.Next);
    }
}
