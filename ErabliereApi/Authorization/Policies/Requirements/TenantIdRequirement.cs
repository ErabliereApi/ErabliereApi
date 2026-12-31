using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;

namespace ErabliereApi.Authorization.Policies.Requirements;
/// <summary>
/// Requirement qui contient le tenantId du tenant principal
/// </summary>
public class TenantIdRequirement : IAuthorizationRequirement
{
    /// <summary>
    /// Constructeur par initlaisation
    /// </summary>
    /// <param name="tenantId"></param>
    /// <param name="emetteurAttendu">
    /// L'émetteur exigé, pour un fournisseur dont les jetons n'ont pas de claim de tenant (Supabase)
    /// </param>
    public TenantIdRequirement(string tenantId, string? emetteurAttendu = null)
    {
        TenantId = tenantId;
        EmetteurAttendu = emetteurAttendu;
    }

    /// <summary>
    /// L'émetteur exigé, ou null si c'est le tenant qui est vérifié
    /// </summary>
    public string? EmetteurAttendu { get; }

    /// <summary>
    /// Indique si le jeton de l'utilisateur provient de <see cref="EmetteurAttendu"/>.
    /// Un jeton sans émetteur est refusé.
    /// </summary>
    public bool ProvientDeEmetteurAttendu(ClaimsPrincipal user)
    {
        return EmetteurAttendu != null && user.FindFirst("iss")?.Value == EmetteurAttendu;
    }

    /// <summary>
    /// Le tenantId du tenant principal
    /// </summary>
    public string TenantId { get; }

    /// <summary>
    /// Identifiant pour chercher dans les claims. Ex: context.User.FindFirst(c => c.Type == TenantIDClaimIdentifier);
    /// </summary>
    public const string TenantIDClaimIdentifier = "http://schemas.microsoft.com/identity/claims/tenantid";
}
