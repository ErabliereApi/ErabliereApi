using ErabliereApi.Authorization.Policies.Requirements;
using Microsoft.AspNetCore.Authorization;

namespace ErabliereApi.Authorization.Policies.Handlers;
/// <summary>
/// Handler pour une politique qui s'assure que le tenantId de l'utilisateur est celui du tenant principal.
/// Si ce dernier n'est pas défini, le tenantId est toujours accepté.
/// Si un émetteur est exigé (Supabase), c'est lui qui est vérifié plutôt que le tenant.
/// </summary>
public class TenantIdHandler : AuthorizationHandler<TenantIdRequirement>
{
    /// <inheritdoc />
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, TenantIdRequirement requirement)
    {
        if (requirement.EmetteurAttendu != null)
        {
            if (requirement.ProvientDeEmetteurAttendu(context.User))
            {
                context.Succeed(requirement);
            }
        }
        else if (string.IsNullOrWhiteSpace(requirement.TenantId))
        {
            context.Succeed(requirement);
        }
        else
        {
            var tenantIdClaim = context.User.FindFirst(c => c.Type == TenantIdRequirement.TenantIDClaimIdentifier);

            if (tenantIdClaim == null || tenantIdClaim.Value == requirement.TenantId)
            {
                context.Succeed(requirement);
            }
        }
        
        return Task.CompletedTask;
    }
}