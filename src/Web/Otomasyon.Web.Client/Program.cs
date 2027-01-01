using System.Globalization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Otomasyon.Web.Client;
using Otomasyon.Web.Http;
using Otomasyon.Web.Ui;
using Otomasyon.Web.Ui.Auth;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo("tr-TR");
CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentCulture;

builder.Services.AddAuthorizationCore();
// Before AddOtomasyonUi, which falls back to no live connection (the desktop app until its adapter comes).
builder.Services.AddScoped<Otomasyon.Web.Ui.Live.ILiveTransport, BrowserLiveTransport>();
builder.Services.AddOtomasyonUi();
builder.Services.AddOtomasyonApiClients(sp => new HttpClient(new SessionExpiryHandler(sp.GetRequiredService<ISessionEndListener>) { InnerHandler = new HttpClientHandler() })
{
    BaseAddress = new Uri(builder.HostEnvironment.BaseAddress),
});
builder.Services.AddScoped<Otomasyon.Web.Ui.Excel.IFileDownloader, JsFileDownloader>();
builder.Services.AddScoped<Otomasyon.Web.Ui.Scanning.IBarcodeScanner, JsBarcodeScanner>();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<CookieAuthenticationStateProvider>();
builder.Services.AddScoped<AuthenticationStateProvider>(sp => sp.GetRequiredService<CookieAuthenticationStateProvider>());
builder.Services.AddScoped<IAuthClient>(sp => sp.GetRequiredService<CookieAuthenticationStateProvider>());
builder.Services.AddScoped<ISessionEndListener>(sp => sp.GetRequiredService<CookieAuthenticationStateProvider>());

await builder.Build().RunAsync();
