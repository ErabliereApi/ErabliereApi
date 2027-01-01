using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace ErabliereAPI.Proxy;

/// <summary>
/// Méthodes d'extension pour enregistrer un client authentifié par clé d'API
/// </summary>
public static class CleApiServiceCollectionExtension
{
    /// <summary>
    /// Enregistre <see cref="IErabliereAPIProxy"/> avec une authentification par clé d'API.
    /// </summary>
    /// <returns>Le constructeur du client HTTP, pour y ajouter par exemple <see cref="RetryPolicyHandler"/></returns>
    public static IHttpClientBuilder AddErabliereAPIProxyAvecCleApi(this IServiceCollection services, Action<CleApiOptions> configurer)
    {
        services.Configure(configurer);
        services.TryAddTransient<CleApiHandler>();

        return services
            .AddHttpClient<IErabliereAPIProxy, ErabliereAPIProxy>((client, sp) =>
                new ErabliereAPIProxy(sp.GetRequiredService<IOptions<CleApiOptions>>().Value.BaseUrl, client))
            .AddHttpMessageHandler<CleApiHandler>();
    }
}
