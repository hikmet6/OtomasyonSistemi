using Otomasyon.Desktop.Pages;

namespace Otomasyon.Desktop.Tests.Pages;

/// <summary>The page Blazor starts in, which can use nothing of ours before that.</summary>
public sealed class HostPageTests
{
    private static readonly string Page = PageStage.File("index.html");

    /// <summary>Whether a component threw or Blazor itself gave up is no difference to the person.</summary>
    [Fact]
    public void A_dead_page_says_what_a_failed_one_says()
    {
        Assert.Contains($"<strong>{PageTexts.Failed}</strong>", Page, StringComparison.Ordinal);
        Assert.Contains($"<span>{PageTexts.TypedIsLost}</span>", Page, StringComparison.Ordinal);
        Assert.Contains($"""class="reload">{PageTexts.OpenAnew}</button>""", Page, StringComparison.Ordinal);
    }

    /// <summary>The web can be installed in a browser; here that would be a second program inside the first.</summary>
    [Fact]
    public void Nothing_of_the_installable_web_app_is_in_it()
    {
        Assert.DoesNotContain("manifest", Page, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("serviceWorker", Page, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("""<html lang="tr">""", Page, StringComparison.Ordinal);
    }

    [Fact]
    public void The_policy_lets_nothing_in_from_outside_the_program()
    {
        var policy = Page.Split("Content-Security-Policy\" content=\"")[1].Split('"')[0];

        Assert.StartsWith("default-src 'none'; script-src 'self';", policy, StringComparison.Ordinal);
        Assert.Equal(["'none'", "'self'", "'unsafe-inline'", "data:"],
            policy.Split(';').SelectMany(rule => rule.Trim().Split(' ').Skip(1)).Distinct().Order(StringComparer.Ordinal));
        Assert.Single(policy.Split(';'), rule => rule.Contains("'unsafe-inline'", StringComparison.Ordinal) && rule.Trim().StartsWith("style-src ", StringComparison.Ordinal));
    }
}
