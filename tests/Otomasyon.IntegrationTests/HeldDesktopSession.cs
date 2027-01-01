using Microsoft.Data.SqlClient;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Lets requests meet at one session of the desktop app, whatever else the computer is doing: a connection of the test's own holds the
/// session until each of them has come as far as it can, one after the other, and then lets go.
/// </summary>
internal static class HeldDesktopSession
{
    /// <summary>Held is its row, and no index of it.</summary>
    public const string Row = "PK_DesktopSessions";

    /// <summary>Held is its entry in the index by device, and not the row.</summary>
    public const string EntryOfDevice = "IX_DesktopSessions_DeviceId";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The statuses of the requests, in their order. The user's one session is held in <paramref name="index"/>: whoever wants it there
    /// waits, and a request that ends meanwhile wanted nothing of it.
    /// </summary>
    public static async Task<List<int>> MeetAsync(
        OtomasyonApiFactory factory, Guid userId, string index, params Func<Task<HttpResponseMessage>>[] requests)
    {
        await using var connection = new SqlConnection(factory.DatabaseConnection);
        await connection.OpenAsync(Ct);
        await using var holding = (SqlTransaction)await connection.BeginTransactionAsync(Ct);
        await using var hold = new SqlCommand(
            $"""
            DECLARE @id uniqueidentifier, @device uniqueidentifier;
            SELECT @id = [Id], @device = [DeviceId] FROM [identity].[DesktopSessions] WHERE [UserId] = '{userId}';
            SELECT [Id] FROM [identity].[DesktopSessions] WITH (UPDLOCK, ROWLOCK, INDEX([{index}])) WHERE [Id] = @id AND [DeviceId] = @device;
            """,
            connection,
            holding);
        Assert.NotNull(await hold.ExecuteScalarAsync(Ct));

        List<Task<HttpResponseMessage>> running = [];
        foreach (var request in requests)
        {
            running.Add(request());
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (await DesktopDevices.HeldUpAsync(factory) + running.Count(r => r.IsCompleted) < running.Count)
            {
                Assert.True(DateTime.UtcNow < deadline, $"Request {running.Count} neither waited nor ended.");
                await Task.Delay(20, Ct);
            }
        }

        await holding.CommitAsync(Ct);
        List<int> statuses = [];
        foreach (var sent in running)
        {
            using var answer = await sent;
            statuses.Add((int)answer.StatusCode);
        }

        return statuses;
    }
}
