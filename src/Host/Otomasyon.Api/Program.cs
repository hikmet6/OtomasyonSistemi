using Otomasyon.Api;
using Otomasyon.Infrastructure;
using Otomasyon.Modules.Identity;
using Otomasyon.SharedKernel;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddOtomasyonInfrastructure();
builder.Services.AddIdentityModule(builder.Configuration);
builder.Services.AddAuthorization();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseWebAssemblyDebugging();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

// Serves the Blazor client's files (including _framework) as endpoints with fingerprinting and compression.
// Do not add UseBlazorFrameworkFiles(): its branch intercepts _framework requests these endpoints already
// matched and fails them with a 500.
app.MapStaticAssets();

// Every API endpoint needs a session unless it opts out with AllowAnonymous.
var api = app.MapGroup("/api").RequireAuthorization();
api.MapGet("/health", () => new { status = "ok" }).AllowAnonymous();
api.MapIdentityEndpoints();

// An unknown API route is a real 404 for API callers, never the client shell.
app.MapFallback("/api/{**path}", () => Results.NotFound());

// Every other route belongs to the Blazor client's router.
app.MapFallbackToFile("index.html");

await app.Services.InitializeIdentityModuleAsync();

app.Run();
