using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using System.Collections.Generic;

namespace ErabliereApi.Integration.Test.ApplicationFactory;

/// <summary>
/// Démarre l'API avec l'authentification Azure AD. Les identifiants sont fictifs : aucun jeton n'est
/// validé, ces tests s'authentifient par clé d'API.
/// </summary>
public class AzureADApplicationFactory<TStartup> : ErabliereApiApplicationFactory<TStartup> where TStartup : class
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        var config = new Dictionary<string, string?>
        {
            { "USE_AUTHENTICATION", "true" },
            { "AUTH_PROVIDER", "AzureAD" },
            { "AzureAD:Instance", "https://login.microsoftonline.com/" },
            { "AzureAD:TenantId", "00000000-0000-0000-0000-000000000001" },
            { "AzureAD:ClientId", "00000000-0000-0000-0000-000000000002" }
        };

        builder.UseConfiguration(new ConfigurationBuilder().AddInMemoryCollection(config).Build())
               .ConfigureAppConfiguration(app => app.AddInMemoryCollection(config));
    }
}
