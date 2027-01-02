using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Otomasyon.Infrastructure.Auditing;
using Otomasyon.Modules.Identity.Authorization;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Desktop;
using Otomasyon.Modules.Identity.Devices;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.Modules.Identity;

public static class IdentityModule
{
    /// <summary>The default scheme: whichever session the request has.</summary>
    private const string SessionScheme = "Otomasyon.Session";

    public static IServiceCollection AddIdentityModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Otomasyon")
            ?? throw new InvalidOperationException("ConnectionStrings:Otomasyon is not configured.");

        services.AddDbContext<IdentityModuleDbContext>((provider, options) => options
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", IdentityModuleDbContext.Schema))
            .AddInterceptors(provider.GetRequiredService<AuditingInterceptor>()));

        var lockoutMinutes = configuration.GetValue("Identity:LockoutMinutes", 15);
        var sessionHours = configuration.GetValue("Identity:SessionHours", 10);
        var signInsPerMinute = configuration.GetValue("Identity:SignInsPerMinute", 30);

        services
            .AddIdentityCore<AppUser>(options =>
            {
                options.Password.RequiredLength = 8;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;

                // Wrong passwords for one user from one device, or from one network of strangers: enough for typing errors and too few to
                // guess by. Read by DeviceAttempts and StrangerAttempts; Identity's own lock, one for the whole account, is not used.
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(lockoutMinutes);
            })
            .AddRoles<AppRole>()
            .AddEntityFrameworkStores<IdentityModuleDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders();

        // One person's guessing and the work of hashing are bounded per address; a whole shop behind one address stays far below it.
        services.AddSingleton<StrangerAttempts>();
        services.AddRateLimiter(options =>
        {
            options.AddPolicy(AuthEndpoints.RateLimit, http => RateLimitPartition.GetFixedWindowLimiter(
                ClientNetwork.Of(http.Connection.RemoteIpAddress),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = signInsPerMinute, Window = TimeSpan.FromMinutes(1) }));
            options.OnRejected = (rejected, _) => new ValueTask(Results.Problem(
                statusCode: StatusCodes.Status429TooManyRequests,
                title: "Bu bağlantıdan çok fazla giriş denemesi yapıldı. Bir dakika sonra tekrar deneyin.").ExecuteAsync(rejected.HttpContext));
        });

        // The desktop app's requests go to its own scheme and nowhere else, every other request to the cookie as ever. Each request has
        // one of the two, also where nothing names a scheme (the policies, a challenge).
        services
            .AddAuthentication(SessionScheme)
            .AddPolicyScheme(SessionScheme, displayName: null, options => options.ForwardDefaultSelector =
                http => DesktopRequest.Is(http) ? DesktopSessionHandler.SchemeName : IdentityConstants.ApplicationScheme)
            .AddScheme<DesktopSessionOptions, DesktopSessionHandler>(
                DesktopSessionHandler.SchemeName, options => options.Lifetime = TimeSpan.FromHours(sessionHours))
            .AddIdentityCookies(cookies => cookies.ApplicationCookie!.Configure(options =>
            {
                options.Cookie.Name = "otomasyon.oturum";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Strict;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;

                // A working day; each request extends it, so an idle shared device signs itself out.
                options.ExpireTimeSpan = TimeSpan.FromHours(sessionHours);
                options.SlidingExpiration = true;

                // The API answers with status codes; the Blazor client decides where to navigate.
                options.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
            }));

        // Its base class writes a line for every request it turns away; the cookie's does so under a name the settings keep quiet.
        services.AddLogging(logging => logging.AddFilter(typeof(DesktopSessionHandler).FullName, LogLevel.Warning));
        services.AddScoped<DesktopSessions>();
        services.AddSingleton<DesktopDeviceToken>();

        // Check each session against the user's security stamp on every request, so deactivation and
        // password resets end open sessions at once. Cheap at this scale (a handful of users).
        services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.Zero);

        services.Configure<BootstrapAdminOptions>(configuration.GetSection(BootstrapAdminOptions.Section));

        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddScoped<IAuthorizationHandler, PermissionHandler>();
        services.AddScoped<PermissionEvaluator>();
        services.AddScoped<EscalationGuard>();

        // The device cookie and the device token are protected with the same Data Protection key ring as the session cookie.
        services.AddDataProtection();
        services.AddHttpContextAccessor();
        services.AddScoped<DeviceCookie>();
        services.AddScoped<RequestDevice>();
        services.AddScoped<DeviceRegistry>();
        services.AddScoped<DeviceAttempts>();
        services.AddScoped<SignInFlow>();
        services.AddScoped<IBranchAccess, BranchAccess>();
        services.AddScoped<IUserDirectory, UserDirectory>();
        services.TryAddScoped<IRequestChannel, DeviceRequestChannel>();
        services.AddScoped<ILiveAccess, LiveAccessReader>();

        services.AddSingleton(new PermissionDefinition(
            IdentityPermissions.Login, "Sistem", "Oturum", "Giriş", "Uygulamaya giriş yapar"));
        services.AddSingleton(new PermissionDefinition(
            IdentityPermissions.UsersView, "Kimlik", "Kullanıcılar", "Görüntüle", "Kullanıcı listesini görür"));
        services.AddSingleton(new PermissionDefinition(
            IdentityPermissions.UsersManage, "Kimlik", "Kullanıcılar", "Yönet",
            "Kullanıcı ekler, düzenler, pasife alır, şifre sıfırlar, rol ve kişisel izin atar"));
        services.AddSingleton(new PermissionDefinition(
            IdentityPermissions.RolesManage, "Kimlik", "Roller", "Yönet", "Rolleri ve rol izinlerini düzenler"));
        services.AddSingleton(new PermissionDefinition(
            IdentityPermissions.DevicesView, "Kimlik", "Cihazlar", "Görüntüle", "Cihaz listesini ve onay bekleyen cihazları görür"));
        services.AddSingleton(new PermissionDefinition(
            IdentityPermissions.DevicesManage, "Kimlik", "Cihazlar", "Yönet",
            "Cihazları onaylar; adını, türünü ve izinli kullanıcılarını seçer; iptal eder"));

        return services;
    }

    /// <summary>
    /// Beside <see cref="AddIdentityModule"/>, for the command on the server only: the application itself has no way to it.
    /// </summary>
    public static IServiceCollection AddAdministratorRecovery(this IServiceCollection services)
    {
        // A password is set through a token made and used at once, so it needs no key that lasts and leaves the application's alone.
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        return services.AddScoped<IAdministratorRecovery, AdministratorRecovery>();
    }

    /// <summary>Maps the module's endpoints under the host's <c>/api</c> group.</summary>
    public static IEndpointRouteBuilder MapIdentityEndpoints(this IEndpointRouteBuilder api)
    {
        AuthEndpoints.Map(api);
        UserEndpoints.Map(api);
        RoleEndpoints.Map(api);
        PermissionEndpoints.Map(api);
        DeviceEndpoints.Map(api);
        BranchAccessEndpoints.Map(api);
        FavoriteEndpoints.Map(api);
        return api;
    }

    /// <summary>
    /// Applies the module's migrations, syncs the permission catalog, ensures the starting roles and,
    /// on an empty database, creates the first administrator from the <c>Bootstrap:Admin</c> settings.
    /// </summary>
    public static async Task InitializeIdentityModuleAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        await IdentitySetup.RunAsync(scope.ServiceProvider, cancellationToken);
    }
}
