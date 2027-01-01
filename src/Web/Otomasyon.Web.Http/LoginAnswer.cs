using System.Net;
using System.Text.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Auth;

namespace Otomasyon.Web.Http;

/// <summary>What the server's answer to a sign-in means. The browser and the desktop app ask at different addresses and are refused alike.</summary>
public static class LoginAnswer
{
    public static async Task<LoginOutcome> OutcomeAsync(HttpResponseMessage response) => response.StatusCode switch
    {
        HttpStatusCode.OK => LoginOutcome.Succeeded,
        HttpStatusCode.Unauthorized => LoginOutcome.InvalidCredentials,
        HttpStatusCode.Locked => LoginOutcome.LockedOut,
        HttpStatusCode.TooManyRequests => LoginOutcome.TooManyAttempts,
        HttpStatusCode.Forbidden => await DeviceOutcomeAsync(response),
        _ => LoginOutcome.Failed,
    };

    /// <summary>A refused sign-in with the right password: the device waits, was revoked, or is not for this user.</summary>
    private static async Task<LoginOutcome> DeviceOutcomeAsync(HttpResponseMessage response)
    {
        // Not from the content's own stream, which gives the answer only once: the desktop app reads the token of its computer out of it too.
        using var body = new MemoryStream(await response.Content.ReadAsByteArrayAsync());
        try
        {
            using var problem = JsonDocument.Parse(body);
            if (problem.RootElement.ValueKind == JsonValueKind.Object
                && problem.RootElement.TryGetProperty(LoginProblem.DeviceStatus, out var status))
            {
                return status.GetString() switch
                {
                    nameof(DeviceStatus.Pending) => LoginOutcome.DevicePending,
                    nameof(DeviceStatus.Revoked) => LoginOutcome.DeviceRevoked,
                    _ => LoginOutcome.Failed,
                };
            }
        }
        catch (JsonException)
        {
            // Not the API's problem response; fall through.
        }

        return LoginOutcome.NotAllowedOnDevice;
    }
}
