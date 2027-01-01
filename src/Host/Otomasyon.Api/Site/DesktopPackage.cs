using Microsoft.Extensions.FileProviders;

namespace Otomasyon.Api.Site;

/// <summary>
/// Where the computers get the desktop app and its updates from (ADR 0035): the files deploy/masaustu-paket.sh made, out of the folder "masaustu"
/// of the release that runs, so a step back to an older release brings its program back too. For everybody: a computer that has no program yet has
/// no session either, and what the program trusts is the signature, not the place.
/// </summary>
internal static class DesktopPackage
{
    private const string Folder = "masaustu";

    private const string Setup = "Otomasyon-Kurulum.exe";

    private const string Missing = "Masaüstü programı bu adreste yok; henüz yayınlanmamış olabilir.";

    private static readonly string[] Reading = [HttpMethods.Get, HttpMethods.Head];

    public static void MapDesktopPackage(this WebApplication app)
    {
        var package = app.MapGroup(Folder).AllowAnonymous();
        package.MapMethods("/", Reading, (IWebHostEnvironment site) => Find(site, Setup) is null ? NotHere() : Results.Redirect($"/{Folder}/{Setup}"));

        // The next release has other bytes under these names.
        foreach (var name in (string[])["releases.win.json", "releases.win.json.sig", Setup])
        {
            package.MapMethods(name, Reading, (IWebHostEnvironment site, HttpResponse answer) => Send(site, answer, name, "no-cache"));
        }

        // A package has its version in its name.
        package.MapMethods("{version}-full.nupkg", Reading, (string version, IWebHostEnvironment site, HttpResponse answer) =>
            Send(site, answer, $"{version}-full.nupkg", "public, max-age=31536000, immutable"));

        // Anything else would get the page of the web application, as every address does that nobody knows.
        package.MapMethods("{**other}", Reading, NotHere);
    }

    private static IResult Send(IWebHostEnvironment site, HttpResponse answer, string name, string cacheControl)
    {
        if (Find(site, name) is not { PhysicalPath: { } path })
        {
            return NotHere();
        }

        answer.Headers.CacheControl = cacheControl;
        return Results.File(path, enableRangeProcessing: true);
    }

    /// <summary>Among the files that are there, so that no path is made of what somebody wrote into the address.</summary>
    private static IFileInfo? Find(IWebHostEnvironment site, string name) =>
        site.ContentRootFileProvider.GetDirectoryContents(Folder).FirstOrDefault(file => file.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static IResult NotHere() => Results.Text(Missing, statusCode: StatusCodes.Status404NotFound);
}
