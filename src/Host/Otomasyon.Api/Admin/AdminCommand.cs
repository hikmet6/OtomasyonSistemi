using System.Globalization;
using Microsoft.Data.SqlClient;
using Otomasyon.Api.Site;
using Otomasyon.Infrastructure;
using Otomasyon.Modules.Identity;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Api.Admin;

/// <summary>
/// <c>dotnet Otomasyon.Api.dll admin &lt;command&gt;</c> (T1-18): for the person with access to the server, when no administrator
/// can sign in. Only the Identity module on the database of the settings: it may run while the service runs, which sees a change
/// with the next request. Answers 0 when done, 1 when refused or failed, 2 when it was written wrongly.
/// </summary>
internal static class AdminCommand
{
    public const string Name = "admin";

    private const int Done = 0;
    private const int Failed = 1;
    private const int Misused = 2;

    private const string Usage = """
        Hiçbir yönetici giriş yapamadığında kullanılır. Yalnız Yönetici rolündeki kullanıcılara dokunur.

          status                                       yöneticiler ve cihazlar, ne durumda oldukları
          approve-device <cihaz no> --kind phone       bekleyen cihazı onaylar (telefon)
          approve-device <cihaz no> --kind desktop     bekleyen cihazı onaylar (bilgisayar)
          approve-device <cihaz no> --kind app         bekleyen cihazı onaylar (masaüstü uygulaması)
          clear-work-network <kullanıcı>               "yalnızca işyeri ağından" kısıtını kaldırır
          activate <kullanıcı>                         kullanıcıyı aktif yapar, kilidini açar
          reset-password <kullanıcı>                   yeni şifre verir; şifre sorulur, komuta yazılmaz
        """;

    public static Task<int> RunAsync(string[] command)
    {
        var folder = AppContext.BaseDirectory;
        var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? Environments.Production;
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(folder, "appsettings.json"), optional: true)
            .AddJsonFile(Path.Combine(folder, $"appsettings.{environment}.json"), optional: true)
            .AddEnvironmentVariables()
            .Build();
        return RunAsync(command, configuration, new AdminTerminal(), CancellationToken.None);
    }

    public static async Task<int> RunAsync(string[] command, IConfiguration configuration, IAdminTerminal terminal, CancellationToken cancellationToken)
    {
        if (command is ["help" or "--help" or "-h"])
        {
            await terminal.Out.WriteLineAsync(Usage);
            return Done;
        }

        // What was written is not repeated: it may hold a password.
        if (Read(command) is not { } run)
        {
            await terminal.Error.WriteLineAsync(Usage);
            return Misused;
        }

        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("Otomasyon")))
        {
            await terminal.Error.WriteLineAsync("ConnectionStrings__Otomasyon ayarı yok. Komutu sunucuda \"otomasyon-admin\" ile çalıştırın; ayarları o yükler.");
            return Failed;
        }

        try
        {
            var connection = new SqlConnectionStringBuilder(configuration.GetConnectionString("Otomasyon"));
            if (await DatabaseVersion.ProblemAsync(connection.ConnectionString, cancellationToken) is { } newer)
            {
                await terminal.Error.WriteLineAsync(newer);
                return Failed;
            }

            await using var services = Services(configuration);
            await using var scope = services.CreateAsyncScope();
            var recovery = scope.ServiceProvider.GetRequiredService<IAdministratorRecovery>();
            if (await recovery.ProblemAsync(cancellationToken) is { } problem)
            {
                await terminal.Error.WriteLineAsync(problem);
                return Failed;
            }

            // After a trial restore two databases look alike, so the one in hand is named; never the rest of the connection.
            return await run(new Work(recovery, terminal, $"{connection.DataSource} / {connection.InitialCatalog}", cancellationToken));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await terminal.Error.WriteLineAsync($"Komut tamamlanamadı: {exception.Message}");
            return Failed;
        }
    }

    private sealed record Work(IAdministratorRecovery Recovery, IAdminTerminal Terminal, string Database, CancellationToken Cancelled);

    private static Func<Work, Task<int>>? Read(string[] command) => command switch
    {
        ["status"] => StatusAsync,
        ["approve-device", var id, "--kind", var kind] when Guid.TryParse(id, out var device) && KindOf(kind) is { } channel =>
            work => ChangeAsync(work, work.Recovery.ApproveDeviceAsync(device, channel, work.Cancelled)),
        ["clear-work-network", var user] => work => ChangeAsync(work, work.Recovery.ClearWorkNetworkAsync(user, work.Cancelled)),
        ["activate", var user] => work => ChangeAsync(work, work.Recovery.ActivateAsync(user, work.Cancelled)),
        ["reset-password", var user] => work => ResetPasswordAsync(work, user),
        _ => null,
    };

    private static Channels? KindOf(string text) => text switch
    {
        "phone" => Channels.Phone,
        "desktop" => Channels.Computer,
        "app" => Channels.DesktopApp,
        _ => null,
    };

    private static string NameOf(Channels kind) => kind switch
    {
        Channels.Phone => "telefon",
        Channels.DesktopApp => "masaüstü uygulaması",
        _ => "bilgisayar",
    };

    /// <summary>No host: nothing here listens, runs a job or migrates.</summary>
    private static ServiceProvider Services(IConfiguration configuration)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<ICurrentUser, NobodySignedIn>();
        services.AddOtomasyonInfrastructure();
        services.AddIdentityModule(configuration);
        services.AddAdministratorRecovery();
        return services.BuildServiceProvider();
    }

    private static async Task<int> ResetPasswordAsync(Work work, string user)
    {
        var terminal = work.Terminal;
        string? password;
        if (terminal.CanAsk)
        {
            password = terminal.AskHidden($"{user} için yeni şifre: ");
            if (terminal.AskHidden("Yeni şifre (tekrar): ") != password)
            {
                await terminal.Error.WriteLineAsync("İki yazım aynı değil; şifre değişmedi.");
                return Failed;
            }
        }
        else
        {
            password = await terminal.In.ReadLineAsync(work.Cancelled);
        }

        if (string.IsNullOrEmpty(password))
        {
            await terminal.Error.WriteLineAsync("Şifre boş; değişmedi.");
            return Failed;
        }

        return await ChangeAsync(work, work.Recovery.ResetPasswordAsync(user, password, work.Cancelled));
    }

    private static async Task<int> ChangeAsync(Work work, Task<RecoveryResult> change)
    {
        var terminal = work.Terminal;
        var result = await change;
        if (result.Outcome == RecoveryOutcome.Refused)
        {
            await terminal.Error.WriteLineAsync(result.Message);
            return Failed;
        }

        var person = Environment.GetEnvironmentVariable("SUDO_USER") ?? Environment.UserName;
        var noted = result.Outcome != RecoveryOutcome.Changed
            || terminal.WriteToJournal($"{result.Message} (veritabanı: {work.Database}, sunucu kullanıcısı: {person})");
        await terminal.Out.WriteLineAsync(result.Message);
        if (!noted)
        {
            await terminal.Error.WriteLineAsync("Uyarı: değişiklik yapıldı ama sunucu günlüğüne yazılamadı; kayıtta yalnız değişme zamanı kaldı.");
        }

        return Done;
    }

    private static async Task<int> StatusAsync(Work work)
    {
        var status = await work.Recovery.StatusAsync(work.Cancelled);
        var output = work.Terminal.Out;
        await output.WriteLineAsync($"Veritabanı: {work.Database}");
        await output.WriteLineAsync();
        await output.WriteLineAsync("Yöneticiler:");
        foreach (var user in status.Administrators)
        {
            List<string> states = [user.IsActive ? "aktif" : "PASİF"];
            if (user.WorkNetworkOnly)
            {
                states.Add("yalnız işyeri ağından");
            }

            await output.WriteLineAsync($"  {user.UserName} ({user.FullName}): {string.Join(", ", states)}");
            foreach (var refusal in user.Refusals)
            {
                var where = refusal.DeviceId is { } device ? $"{device}  {Plain(refusal.DeviceName)}" : "bütün onaylı cihazlarda";
                await output.WriteLineAsync($"      kilitli ({Time(refusal.Until)} saatine kadar): {where}");
            }
        }

        await DevicesAsync("Onay bekleyen cihazlar:", DeviceStatus.Pending, d =>
            $"onay bekliyor, {(d.Kind == Channels.DesktopApp ? $"{NameOf(d.Kind)}, " : null)}giriş yapan: {d.RequestedBy ?? "bilinmiyor"}");
        await DevicesAsync("Onaylı cihazlar:", DeviceStatus.Approved, d =>
            $"{d.Name}, {NameOf(d.Kind)}, {(d.UserNames.Count == 0 ? "herkese açık" : $"yalnız: {string.Join(", ", d.UserNames)}")}");
        return Done;

        async Task DevicesAsync(string title, DeviceStatus wanted, Func<RecoveryDevice, string> describe)
        {
            await output.WriteLineAsync();
            await output.WriteLineAsync(title);
            var devices = status.Devices.Where(d => d.Status == wanted).ToList();
            if (devices.Count == 0)
            {
                await output.WriteLineAsync("  yok");
            }

            foreach (var device in devices)
            {
                await output.WriteLineAsync($"  {device.Id}  {describe(device)}");
                await output.WriteLineAsync($"      son giriş: {Time(device.LastSeenAt ?? device.CreatedAt)}; {(device.Kind == Channels.DesktopApp ? "uygulama" : "tarayıcı")}: {Plain(device.UserAgent)}");
            }
        }
    }

    private static string Time(DateTimeOffset instant) => IstanbulTime.Of(instant).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

    /// <summary>A browser writes its own name, so it may hold anything, also what a terminal would obey.</summary>
    private static string Plain(string? text) =>
        string.IsNullOrEmpty(text) ? "bilinmiyor" : new string([.. text.Select(c => char.IsControl(c) ? '?' : c)]);

    private sealed class NobodySignedIn : ICurrentUser
    {
        public Guid? UserId => null;
    }
}
