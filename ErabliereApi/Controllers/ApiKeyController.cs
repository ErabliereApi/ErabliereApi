using ErabliereApi.Authorization;
using ErabliereApi.Authorization.Policies.Requirements;
using ErabliereApi.Depot.Sql;
using ErabliereApi.Donnees;
using ErabliereApi.Donnees.Action.Put;
using ErabliereApi.Services;
using ErabliereApi.Services.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.EntityFrameworkCore;

namespace ErabliereApi.Controllers;

/// <summary>
/// Contrôler permettant de gérer les clés d'API.
/// </summary>
[Route("access/[controller]")]
[ApiController]
public class ApiKeyController : ControllerBase
{
    private readonly ErabliereDbContext _context;
    private readonly IApiKeyService _apiApiKeyService;
    private readonly TenantIdRequirement _tenantIdRequirement;

    /// <summary>
    /// Constructeur
    /// </summary>
    /// <param name="context"></param>
    /// <param name="apiKeyService"></param>
    /// <param name="tenantIdRequirement"></param>
    public ApiKeyController(ErabliereDbContext context, IApiKeyService apiKeyService, TenantIdRequirement tenantIdRequirement)
    {
        _context = context;
        _apiApiKeyService = apiKeyService;
        _tenantIdRequirement = tenantIdRequirement;
    }

    /// <summary>
    /// Permet de lister les clés d'API.
    /// </summary>
    [HttpGet]
    [EnableQuery]
    [Authorize(Roles = "administrateur", Policy = "TenantIdPrincipal")]
    public IQueryable<ApiKey> GetApiKeys()
    {
        return _context.ApiKeys.Select(k => new ApiKey
        {
            Id = k.Id,
            Name = k.Name,
            CreationTime = k.CreationTime,
            CustomerId = k.CustomerId,
            DeletionTime = k.DeletionTime,
            RevocationTime = k.RevocationTime,
            SubscriptionId = k.SubscriptionId,
            Key = "***",
            Customer = k.Customer,
            AuthorizeUris = k.AuthorizeUris,
            AuthorizeVerbs = k.AuthorizeVerbs,
            LastUsage = k.LastUsage
        });
    }

    /// <summary>
    /// Permet de créer une nouvelle clé d'API.
    /// </summary>
    [HttpPost]
    [Authorize(Roles = "administrateur", Policy = "TenantIdPrincipal")]
    public async Task<IActionResult> CreateApiKey([FromBody] PostApiKey postApiKey, CancellationToken token)
    {
        if (postApiKey.CustomerId == null)
        {
            ModelState.AddModelError("CustomerId", "CustomerId is required.");

            return BadRequest(new ValidationProblemDetails(ModelState));
        }

        var cust = await _context.Customers.FirstOrDefaultAsync(c => c.Id == postApiKey.CustomerId, token);

        if (cust == null)
        {
            ModelState.AddModelError("CustomerId", "Customer not found.");

            return BadRequest(new ValidationProblemDetails(ModelState));
        }

        var (apikey, originalKey) = await _apiApiKeyService.CreateApiKeyAsync(new CreateApiKeyParameters { Customer = cust, Name = postApiKey.Name }, token);

        return Ok(new
        {
            apikey.Id,
            apikey.Name,
            HeaderName = ApiKeyMiddleware.XApiKeyHeader,
            Key = originalKey,
            apikey.CreationTime,
            apikey.CustomerId,
            apikey.AuthorizeVerbs,
            apikey.AuthorizeUris
        });
    }

    /// <summary>
    /// Permet de modifier le nom d'une clé d'API.
    /// </summary>
    [HttpPut("{id}/name")]
    [Authorize]
    [ProducesResponseType(204)]
    public async Task<IActionResult> UpdateApiKeyName(Guid id, [FromBody] PutApiKeyName param, CancellationToken token)
    {
        var user = UsersUtils.GetUniqueName(HttpContext.RequestServices.CreateScope(), User);

        var customer = await _context.Customers.FirstOrDefaultAsync(c => c.UniqueName == user, token);

        if (customer == null)
        {
            return Forbid();
        }

        var apiKey = await _context.ApiKeys.FirstOrDefaultAsync(k => k.Id == id, token);

        if (apiKey == null)
        {
            return NotFound();
        }

        if (apiKey.CustomerId != customer.Id)
        {
            return Forbid();
        }

        if (string.IsNullOrWhiteSpace(param.Name))
        {
            ModelState.AddModelError("Name", "Name is required.");

            return BadRequest(new ValidationProblemDetails(ModelState));
        }

        apiKey.Name = param.Name;
        await _context.SaveChangesAsync(token);
        return NoContent();
    }

    /// <summary>
    /// Permet de modifier les restriction d'uri et méthode
    /// </summary>
    [HttpPut("{id}/restriction")]
    [Authorize]
    [ProducesResponseType(204)]
    public async Task<IActionResult> UpdateApiKeyRestriction(Guid id, [FromBody] PutApiKeyRestriction param, CancellationToken token)
    {
        var user = UsersUtils.GetUniqueName(HttpContext.RequestServices.CreateScope(), User);

        var customer = await _context.Customers.FirstOrDefaultAsync(c => c.UniqueName == user, token);

        if (customer == null)
        {
            return Forbid();
        }

        var apiKey = await _context.ApiKeys.FirstOrDefaultAsync(k => k.Id == id, token);

        if (apiKey == null)
        {
            return NotFound();
        }

        if (apiKey.CustomerId != customer.Id)
        {
            return Forbid();
        }

        if (param.AuthorizeUris != null)
        {
            apiKey.AuthorizeUris = param.AuthorizeUris;
        }

        if (param.AuthorizeVerbs != null)
        {
            apiKey.AuthorizeVerbs = param.AuthorizeVerbs;
        }
        
        await _context.SaveChangesAsync(token);

        return NoContent();
    }

    /// <summary>
    /// Permet de révoquer une clé d'API.
    /// </summary>
    [HttpPut("{id}/revoke")]
    [Authorize(Roles = "administrateur", Policy = "TenantIdPrincipal")]
    [ProducesResponseType(204)]
    public async Task<IActionResult> RevokeApiKey(Guid id, CancellationToken token)
    {
        var apiKey = await _context.ApiKeys.FirstOrDefaultAsync(k => k.Id == id, token);

        if (apiKey == null)
        {
            return NotFound();
        }

        apiKey.RevocationTime = DateTimeOffset.Now;

        await _context.SaveChangesAsync(token);

        return NoContent();
    }

    /// <summary>
    /// Permet de supprimer une clé d'API.
    /// </summary>
    [HttpDelete("{id}")]
    [Authorize]
    [ProducesResponseType(204)]
    public async Task<IActionResult> DeleteApiKey(Guid id, CancellationToken token)
    {
        var isAdmin = User.IsInRole("administrateur");
        var isMainTenant = _tenantIdRequirement.EmetteurAttendu != null ?
            _tenantIdRequirement.ProvientDeEmetteurAttendu(User) :
            User.FindFirst(c => c.Type == TenantIdRequirement.TenantIDClaimIdentifier)?.Value == _tenantIdRequirement.TenantId;

        if (isAdmin && isMainTenant)
        {
            var apiKey = await _context.ApiKeys.FirstOrDefaultAsync(k => k.Id == id, token);

            if (apiKey == null)
            {
                return NotFound();
            }

            _context.ApiKeys.Remove(apiKey);

            await _context.SaveChangesAsync(token);

            return NoContent();
        }
        else
        {
            using var scope = HttpContext.RequestServices.CreateScope();

            var unique_name = UsersUtils.GetUniqueName(scope, User);
#nullable disable
            var apiKey = await _context.ApiKeys.FirstOrDefaultAsync(k => k.Id == id && k.Customer.UniqueName == unique_name, token);
#nullable enable
            if (apiKey == null)
            {
                return NoContent();
            }

            _context.ApiKeys.Remove(apiKey);

            await _context.SaveChangesAsync(token);

            return NoContent();
        }
    }
}
