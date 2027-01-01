using ErabliereApi.Depot.Sql;
using ErabliereApi.Donnees;
using ErabliereApi.Services;
using Microsoft.EntityFrameworkCore;
using System.Net;

namespace ErabliereApi.Authorization;

/// <summary>
/// Middleware pour la gestion d'autorisation des clé d'api
/// </summary>
public class ApiKeyMiddleware : IMiddleware
{
    /// <summary>
    /// Nom de l'en-tête HTTP utilisé pour transmettre la clé d'API
    /// </summary>
    public const string XApiKeyHeader = "X-ErabliereApi-ApiKey";

    /// <summary>
    /// Execute the logic needed to track usage of api keys
    /// </summary>
    /// <param name="context"></param>
    /// <param name="next"></param>
    /// <returns></returns>
    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        bool authorizeRequest = true;
        string reason = "Something is wrong with the token";
        // 401 : la clé n'identifie personne. 403 : la clé est valide, mais pas pour cette requête.
        var statusCode = HttpStatusCode.Unauthorized;

        if (context.Request.Headers.TryGetValue(XApiKeyHeader, out var apiKey))
        {
            var apiKeyService = context.RequestServices.GetRequiredService<IApiKeyService>();

            authorizeRequest = apiKeyService.TryHashApiKey(apiKey.ToString(), out var hashkey);

            var dbContext = context.RequestServices.GetRequiredService<ErabliereDbContext>();

            var apiKeyEntity = await dbContext.ApiKeys
                .Include(k => k.Customer)
                .FirstOrDefaultAsync(k => k.Key == hashkey, context.RequestAborted);

            if (apiKeyEntity != null && apiKeyEntity.IsActive())
            {
                var logger = context.RequestServices.GetRequiredService<ILogger<ApiKeyMiddleware>>();

                // SubscriptionId is null when the key is not linked to a subscription, o need to record usage in checkoutservice
                if (apiKeyEntity.SubscriptionId != null)
                {
                    logger.LogInformation("Recording usage for api key with subscription id {SubscriptionId}", apiKeyEntity.SubscriptionId);

                    var checkoutService = context.RequestServices.GetRequiredService<ICheckoutService>();

                    await checkoutService.ReccordUsageAsync(apiKeyEntity);
                }

                // Update the last usage time
                if (apiKeyEntity.LastUsage == null || apiKeyEntity.LastUsage < DateTimeOffset.Now.AddMinutes(-5))
                {
                    apiKeyEntity.LastUsage = DateTimeOffset.Now;
                    dbContext.ApiKeys.Update(apiKeyEntity);
                    await dbContext.TrySaveChangesAsync(context.RequestAborted);
                }
                else
                {
                    logger.LogInformation("Skipping last usage update to reduce db load. apiKeyEntity.LastUsage was {LastUsage}", apiKeyEntity.LastUsage);
                }

                if (!await AuthorizeRequestAsync(context, dbContext, apiKeyEntity))
                {
                    // Une clé restreinte hors de ses routes ou de ses verbes est refusée ici, et non
                    // plus loin par [Authorize] : sur une action [AllowAnonymous], ou quand
                    // l'authentification est désactivée, elle agirait sinon au nom de son client.
                    authorizeRequest = false;
                    statusCode = HttpStatusCode.Forbidden;
                    reason = "The api key is not authorized for this route or verb";
                }
            }
            else
            {
                authorizeRequest = false;
            }
        }

        if (authorizeRequest)
        {
            await next(context);
        }
        else
        {
            context.Response.StatusCode = (int)statusCode;
            if (statusCode == HttpStatusCode.Unauthorized)
            {
                context.Response.Headers.WWWAuthenticate = $"ApiKey header=\"{XApiKeyHeader}\"";
            }
            context.Response.Headers.Append("X-ErabliereApi-ApiKey-Reason", reason);
        }
    }

    private static async Task<bool> AuthorizeRequestAsync(HttpContext context, ErabliereDbContext dbContext, ApiKey apiKeyEntity)
    {
        var apiKeyAuthContext = context.RequestServices.GetRequiredService<ApiKeyAuthorizationContext>();

        var authorizeVerb = apiKeyEntity.AuthorizeVerbs == null || apiKeyEntity.AuthorizeVerbs.Contains(context.Request.Method, StringComparison.InvariantCultureIgnoreCase);
        var authorizeUri = apiKeyEntity.AuthorizeUris == null || VerifyUris(apiKeyEntity.AuthorizeUris, context.Request.Path);

        if (!(authorizeVerb && authorizeUri))
        {
            return false;
        }

        apiKeyAuthContext.Authorize = true;
        apiKeyAuthContext.Customer = await dbContext.Customers.FindAsync([apiKeyEntity.CustomerId], cancellationToken: context.RequestAborted);
        apiKeyAuthContext.ApiKey = apiKeyEntity;

        return true;
    }

    private static bool VerifyUris(string authorizeUris, PathString path)
    {
        var uris = authorizeUris.Split("|||");

        foreach (var uri in uris)
        {
            if (path.StartsWithSegments(uri))
            {
                return true;
            }
        }

        return false;
    }
}
