using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.Modules.Identity.Authorization;

internal sealed record PermissionRequirement(string PermissionKey) : IAuthorizationRequirement;

/// <summary>Turns a <c>permission:{key}</c> policy name into a requirement checked against the catalog grants.</summary>
internal sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (!policyName.StartsWith(PermissionPolicy.Prefix, StringComparison.Ordinal))
        {
            return await base.GetPolicyAsync(policyName);
        }

        return new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .AddRequirements(new PermissionRequirement(policyName[PermissionPolicy.Prefix.Length..]))
            .Build();
    }
}

internal sealed class PermissionHandler(PermissionEvaluator evaluator, IRequestChannel channel)
    : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            && await evaluator.HasAsync(userId, requirement.PermissionKey, channel.Current))
        {
            context.Succeed(requirement);
        }
    }
}

/// <summary>
/// Until registered devices (issue 03) tell phones from computers, every request counts as coming
/// from a computer.
/// </summary>
internal sealed class DefaultRequestChannel : IRequestChannel
{
    public Channels Current => Channels.Computer;
}
