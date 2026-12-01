using System.Net;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The API host with the production channel: every request's channel comes from the registered
/// device its cookie names. Holds the administrator's first device, approved automatically at setup,
/// so tests in one class share it whatever order they run in.
/// </summary>
public sealed class DeviceFlowApiFactory : OtomasyonApiFactory
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private BrowserClient? _administrator;

    protected override bool ChannelFromTestHeader => false;

    /// <summary>The administrator signed in on the first device, which setup approves as a computer.</summary>
    internal async Task<BrowserClient> AdministratorAsync()
    {
        await _gate.WaitAsync(TestContext.Current.CancellationToken);
        try
        {
            if (_administrator is null)
            {
                var client = new BrowserClient(this);
                using var login = await client.LoginAsync(AdminUserName, AdminPassword);
                Assert.Equal(HttpStatusCode.OK, login.StatusCode);
                _administrator = client;
            }

            return _administrator;
        }
        finally
        {
            _gate.Release();
        }
    }

    public override async ValueTask DisposeAsync()
    {
        _administrator?.Dispose();
        _gate.Dispose();
        await base.DisposeAsync();
    }
}
