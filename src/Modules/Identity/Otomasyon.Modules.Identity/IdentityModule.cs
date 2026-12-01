using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Otomasyon.Infrastructure.Auditing;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.Modules.Identity;

public static class IdentityModule
{
    /// <summary>Role that may manage users until the permission catalog (issue 02) replaces it.</summary>
    public const string AdministratorRole = "Yönetici";

    public static IServiceCollection AddIdentityModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Otomasyon")
            ?? throw new InvalidOperationException("ConnectionStrings:Otomasyon is not configured.");

        services.AddDbContext<IdentityModuleDbContext>((provider, options) => options
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", IdentityModuleDbContext.Schema))
            .AddInterceptors(provider.GetRequiredService<AuditingInterceptor>()));

        var lockoutMinutes = configuration.GetValue("Identity:LockoutMinutes", 15);
        var sessionHours = configuration.GetValue("Identity:SessionHours", 10);

        services
            .AddIdentityCore<AppUser>(options =>
            {
                options.Password.RequiredLength = 8;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;

                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(lockoutMinutes);
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<IdentityModuleDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders();

        services
            .AddAuthentication(IdentityConstants.ApplicationScheme)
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

        // Check each session against the user's security stamp on every request, so deactivation and
        // password resets end open sessions at once. Cheap at this scale (a handful of users).
        services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.Zero);

        services.Configure<BootstrapAdminOptions>(configuration.GetSection(BootstrapAdminOptions.Section));

        return services;
    }

    /// <summary>Maps the module's endpoints under the host's <c>/api</c> group.</summary>
    public static IEndpointRouteBuilder MapIdentityEndpoints(this IEndpointRouteBuilder api)
    {
        AuthEndpoints.Map(api);
        UserEndpoints.Map(api);
        return api;
    }

    /// <summary>
    /// Applies the module's migrations and, on an empty database, creates the first administrator
    /// from the <c>Bootstrap:Admin</c> settings.
    /// </summary>
    public static async Task InitializeIdentityModuleAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var provider = scope.ServiceProvider;

        await provider.GetRequiredService<IdentityModuleDbContext>().Database.MigrateAsync(cancellationToken);

        var roles = provider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        if (!await roles.RoleExistsAsync(AdministratorRole))
        {
            EnsureSucceeded(await roles.CreateAsync(new IdentityRole<Guid>(AdministratorRole)), "create the administrator role");
        }

        var users = provider.GetRequiredService<UserManager<AppUser>>();
        if (await users.Users.AnyAsync(cancellationToken))
        {
            return;
        }

        var bootstrap = provider.GetRequiredService<IOptions<BootstrapAdminOptions>>().Value;
        if (string.IsNullOrWhiteSpace(bootstrap.UserName) || string.IsNullOrWhiteSpace(bootstrap.Password))
        {
            provider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(IdentityModule))
                .LogWarning("No users exist and Bootstrap:Admin is not configured; nobody can sign in yet.");
            return;
        }

        var admin = new AppUser { UserName = bootstrap.UserName, FullName = bootstrap.FullName ?? bootstrap.UserName };
        EnsureSucceeded(await users.CreateAsync(admin, bootstrap.Password), "create the first administrator");
        EnsureSucceeded(await users.AddToRoleAsync(admin, AdministratorRole), "give the first administrator its role");
    }

    private static void EnsureSucceeded(IdentityResult result, string action)
    {
        if (!result.Succeeded)
        {
            var errors = string.Join("; ", result.Errors.Select(error => error.Description));
            throw new InvalidOperationException($"Could not {action}: {errors}");
        }
    }
}

internal sealed class BootstrapAdminOptions
{
    public const string Section = "Bootstrap:Admin";

    public string? UserName { get; set; }

    public string? Password { get; set; }

    public string? FullName { get; set; }
}
