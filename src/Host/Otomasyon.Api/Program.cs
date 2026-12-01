var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseWebAssemblyDebugging();
}

app.UseHttpsRedirection();

// Serves the Blazor client's files (including _framework) as endpoints with fingerprinting and compression.
// Do not add UseBlazorFrameworkFiles(): its branch intercepts _framework requests these endpoints already
// matched and fails them with a 500.
app.MapStaticAssets();

app.MapGet("/api/health", () => new { status = "ok" });

// An unknown API route is a real 404 for API callers, never the client shell.
app.MapFallback("/api/{**path}", () => Results.NotFound());

// Every other route belongs to the Blazor client's router.
app.MapFallbackToFile("index.html");

app.Run();
