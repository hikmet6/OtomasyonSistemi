using Microsoft.Data.SqlClient;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The name as somebody types it. The database takes texts for a user's name that are not the same to the application: blanks at the end,
/// signs nobody sees, full-width letters, and under a Turkish collation the dotless ı. None of them is a new count for guessing.
/// </summary>
public sealed class SignInNameTests(SignInNameTests.Factory factory) : IClassFixture<SignInNameTests.Factory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(Door.Web)]
    [InlineData(Door.App)]
    public async Task However_a_name_is_spelled_its_password_is_looked_at_five_times_and_no_more(Door door)
    {
        var user = await UserAsync("siskin.iki");
        using var stranger = new Seat(factory, door, address: "203.0.113.10");
        var before = factory.Hasher.LooksAtUsers;

        var answers = await stranger.GuessAsync(user.UserName, 5);
        List<int> right = [];
        foreach (var spelling in (string[])[user.UserName + " ", "  " + user.UserName, user.UserName.ToUpperInvariant(), .. Odd(user.UserName)])
        {
            right.Add(await stranger.SignInAsync(spelling));
        }

        Assert.Equal([401, 401, 401, 401, 423], answers);
        Assert.Equal([423, 423, 423, .. Odd(user.UserName).Select(_ => 401)], right);
        Assert.Equal(5, factory.Hasher.LooksAtUsers - before);
    }

    /// <summary>Also from an approved device and from an address that has tried nothing yet.</summary>
    [Theory]
    [InlineData(Door.Web)]
    [InlineData(Door.App)]
    public async Task A_name_with_signs_that_are_not_the_users_is_nobodys(Door door)
    {
        var user = await UserAsync("siskin.uc");
        using var own = await Seat.SignedInAsync(factory, await factory.AdministratorAsync(), door, user);

        foreach (var spelling in Odd(user.UserName))
        {
            using var stranger = new Seat(factory, door, address: "203.0.113.11");
            Assert.Equal((401, 401), (await own.SignInAsync(spelling), await stranger.SignInAsync(spelling)));
        }

        Assert.Equal(200, await own.SignInAsync(user.UserName));
    }

    [Theory]
    [InlineData(Door.Web)]
    [InlineData(Door.App)]
    public async Task No_spelling_tells_whether_the_name_exists(Door door)
    {
        var user = await UserAsync("isik.var");
        var nobody = $"isik.yok.{Guid.NewGuid().ToString("N")[..6]}";

        var (known, unknown) = (await AnswersAsync(user.UserName, "203.0.113.12"), await AnswersAsync(nobody, "203.0.113.13"));

        Assert.Equal(unknown, known);
        Assert.Contains(401, known);
        Assert.Contains(423, known);

        async Task<List<int>> AnswersAsync(string name, string address)
        {
            using var stranger = new Seat(factory, door, address: address);
            List<int> answers = [];
            for (var i = 0; i < 3; i++)
            {
                foreach (var spelling in (string[])[name, name + " ", name.ToUpperInvariant(), name.Replace('i', 'ı'), name.Replace('i', 'İ'), .. Odd(name)])
                {
                    answers.Add(await stranger.SignInAsync(spelling, Seat.Wrong));
                }
            }

            return answers;
        }
    }

    /// <summary>A phone writes a capital at the start and often a blank at the end.</summary>
    [Fact]
    public async Task A_name_in_other_letter_case_or_with_a_blank_signs_in()
    {
        var user = await UserAsync("isiklar.kisi");
        using var own = await Seat.SignedInAsync(factory, await factory.AdministratorAsync(), Door.Web, user);

        foreach (var spelling in (string[])[user.UserName.ToUpperInvariant(), "I" + user.UserName[1..], "I" + user.UserName[1..] + " ", user.UserName + "  ", " " + user.UserName])
        {
            Assert.Equal(200, await own.SignInAsync(spelling));
        }
    }

    /// <summary>There the database takes ı for the I of the stored name, so somebody may sign in that way today.</summary>
    [Fact]
    public async Task On_a_database_with_a_Turkish_collation_a_name_with_a_dotless_i_signs_in_and_has_the_same_count()
    {
        await using var turkish = new DeviceFlowApiFactory();
        var database = new SqlConnectionStringBuilder(turkish.DatabaseConnection);
        await using (var connection = new SqlConnection(new SqlConnectionStringBuilder(turkish.DatabaseConnection) { InitialCatalog = "master" }.ConnectionString))
        {
            await connection.OpenAsync(Ct);
            foreach (var sql in (string[])[$"CREATE DATABASE [{database.InitialCatalog}] COLLATE Turkish_100_CI_AS", $"ALTER DATABASE [{database.InitialCatalog}] SET READ_COMMITTED_SNAPSHOT ON"])
            {
                await using var command = new SqlCommand(sql, connection);
                await command.ExecuteNonQueryAsync(Ct);
            }
        }

        var admin = await turkish.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, "isiklar", []);
        using var own = await Seat.SignedInAsync(turkish, admin, Door.Web, user);
        using var stranger = new Seat(turkish, Door.Web, address: "203.0.113.14");

        foreach (var spelling in (string[])["ISIKLAR", "Isiklar", "ısıklar", "Isıklar "])
        {
            Assert.Equal(200, await own.SignInAsync(spelling));
        }

        await stranger.GuessAsync("isiklar", 3);
        Assert.Equal([401, 423], await stranger.GuessAsync("ısıklar", 2));
        Assert.Equal(423, await stranger.SignInAsync("Isiklar"));
    }

    /// <summary>What a collation may take for the name although it is another text.</summary>
    private static string[] Odd(string name) =>
    [
        name + "\uFEFF", name + "\u200E", name + "\0", name.Insert(2, "\u00AD"),
        string.Concat(name.Select(c => c is > ' ' and <= '~' ? (char)(c + 0xFEE0) : c)),
    ];

    private async Task<UserSummary> UserAsync(string name) =>
        await TestUsers.CreateAsync((await factory.AdministratorAsync()).Http, $"{name}.{Guid.NewGuid().ToString("N")[..6]}", []);

    public sealed class Factory : WatchedFactory;
}
