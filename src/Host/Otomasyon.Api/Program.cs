using Otomasyon.Api;
using Otomasyon.Api.Admin;
using Otomasyon.Api.Excel;
using Otomasyon.Api.Live;
using Otomasyon.Api.Site;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Infrastructure;
using Otomasyon.Modules.Catalog;
using Otomasyon.Modules.Crm;
using Otomasyon.Modules.Identity;
using Otomasyon.Modules.Inventory;
using Otomasyon.Modules.Jobs;
using Otomasyon.Modules.Organization;
using Otomasyon.Modules.Parties;
using Otomasyon.Modules.Reporting;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel;

// "dotnet Otomasyon.Api.dll admin ..." is the way back in on the server (T1-18): no web server, no job, no migration.
if (args is [AdminCommand.Name, .. var command])
{
    return await AdminCommand.RunAsync(command);
}

var builder = WebApplication.CreateBuilder(args);

// The settings of the server come first: without them nothing is started (T1-18).
builder.AddSite();

builder.Services.AddOpenApi();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddOtomasyonInfrastructure();
builder.Services.AddScoped<IImportPermissions, HttpImportPermissions>();
builder.Services.AddOrganizationModule(builder.Configuration);
builder.Services.AddPartiesModule(builder.Configuration);
builder.Services.AddCatalogModule(builder.Configuration);
builder.Services.AddInventoryModule(builder.Configuration);
builder.Services.AddCrmModule(builder.Configuration);
builder.Services.AddJobsModule(builder.Configuration);
builder.Services.AddIdentityModule(builder.Configuration);
builder.Services.AddReportingModule(builder.Configuration);
builder.Services.AddLiveUpdates(builder.Configuration);
builder.Services.AddAuthorization();

var app = builder.Build();

app.UseSite();

// After the proxy's headers are read: the sign-in limit counts by the visitor's address.
app.UseRateLimiter();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseWebAssemblyDebugging();
}

app.UseAuthentication();
app.UseAuthorization();

// Serves the Blazor client's files (including _framework) as endpoints with fingerprinting and compression.
// Do not add UseBlazorFrameworkFiles(): its branch intercepts _framework requests these endpoints already
// matched and fails them with a 500.
app.MapStaticAssets();

// Every API endpoint needs a session and the login permission on the request's channel, unless it
// opts out with AllowAnonymous. Losing the login permission therefore ends open sessions too.
var api = app.MapGroup("/api").RequireAuthorization(PermissionPolicy.For(IdentityPermissions.Login));
api.MapGet("/health", () => new { status = "ok" }).AllowAnonymous();
api.MapIdentityEndpoints();
api.MapOrganizationEndpoints();
api.MapPartiesEndpoints();
api.MapCatalogEndpoints();
api.MapInventoryEndpoints();
api.MapCrmEndpoints();
api.MapJobsEndpoints();
api.MapReportingEndpoints();
ExcelEndpoints.Map(api);
ExcelEndpoints.MapExports(api);

// Issue 17: the live hub (/api/live) under the same login policy.
api.MapLiveHub();

// An unknown API route is a real 404 for API callers, never the client shell.
app.MapFallback("/api/{**path}", () => Results.NotFound());

app.MapDesktopPackage();

// Every other route belongs to the Blazor client's router. The page names the files of its version, so it is asked for again each time.
app.MapFallbackToFile("index.html", new StaticFileOptions
{
    OnPrepareResponse = context => context.Context.Response.Headers.CacheControl = "no-cache",
});

await app.CheckDatabaseVersionAsync();
await app.Services.InitializeOrganizationModuleAsync();
await app.Services.InitializePartiesModuleAsync();
await app.Services.InitializeCatalogModuleAsync();
await app.Services.InitializeInventoryModuleAsync();
await app.Services.InitializeCrmModuleAsync();
await app.Services.InitializeJobsModuleAsync();
await app.Services.InitializeIdentityModuleAsync();

// The reporting views read the Catalog and Inventory tables: they are created after those modules' migrations.
await app.Services.InitializeReportingModuleAsync();

await app.CheckDatabaseAsync();

app.Run();
return 0;
