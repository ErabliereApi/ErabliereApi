using ErabliereApi.Depot.Sql;
using ErabliereApi.Donnees;
using ErabliereApi.Integration.Test.ApplicationFactory;
using ErabliereApi.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shouldly;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Proxy = ErabliereAPI.Proxy;
using ErabliereAPI.Proxy;
using ApiKey = ErabliereApi.Donnees.ApiKey;
using Capteur = ErabliereApi.Donnees.Capteur;
using Customer = ErabliereApi.Donnees.Customer;
using CustomerErabliere = ErabliereApi.Donnees.CustomerErabliere;
using Erabliere = ErabliereApi.Donnees.Erabliere;

namespace ErabliereApi.Integration.Test;

public class ProxyCleApiAzureADTest(AzureADApplicationFactory<Startup> factory)
    : ProxyCleApiTest(factory), IClassFixture<AzureADApplicationFactory<Startup>>;

public class ProxyCleApiSupabaseTest(SupabaseApplicationFactory<Startup> factory)
    : ProxyCleApiTest(factory), IClassFixture<SupabaseApplicationFactory<Startup>>;

/// <summary>
/// Appels par ErabliereAPI.Proxy avec une clé d'API, comme le fait un client machine.
/// La clé doit se comporter pareil quel que soit le fournisseur d'authentification.
/// </summary>
public abstract class ProxyCleApiTest(ErabliereApiApplicationFactory<Startup> factory)
{
    [Fact]
    public async Task CleValide_LitEtEcritLesDonneesDeSonClient()
    {
        var donnees = await CreerDonneesAsync();
        await CreerDonneesAsync(); // Un autre client, dont les érablières ne doivent pas être retournées
        using var services = CreerServices(donnees.Cle);
        var proxy = services.GetRequiredService<IErabliereAPIProxy>();

        var erablieres = await proxy.ErablieresAllAsync(null, null, null, null, null, null, null);
        await proxy.DonneesCapteurV2Async(donnees.IdCapteur, new Proxy.PostDonneeCapteurV2 { IdCapteur = donnees.IdCapteur, V = 12 });

        erablieres.Select(e => e.Id).ShouldBe([donnees.IdErabliere]);
        using var scope = factory.Services.CreateScope();
        var depot = scope.ServiceProvider.GetRequiredService<ErabliereDbContext>();
        (await depot.DonneesCapteur.SingleAsync(d => d.IdCapteur == donnees.IdCapteur)).Valeur.ShouldBe(12);
    }

    [Theory]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAA==")]
    [InlineData("ceci n'est pas du base64")]
    public async Task CleInvalide_401(string cle)
    {
        using var services = CreerServices(cle);

        var exception = await Should.ThrowAsync<ApiException>(() => ListerErablieresAsync(services));

        exception.StatusCode.ShouldBe((int)HttpStatusCode.Unauthorized);
        exception.Headers["WWW-Authenticate"].ShouldBe([$"ApiKey header=\"{CleApiHandler.EnTete}\""]);
    }

    [Fact]
    public async Task CleRevoquee_401()
    {
        var donnees = await CreerDonneesAsync(c => c.RevocationTime = DateTimeOffset.Now.AddMinutes(-1));
        using var services = CreerServices(donnees.Cle);

        var exception = await Should.ThrowAsync<ApiException>(() => ListerErablieresAsync(services));

        exception.StatusCode.ShouldBe((int)HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task CleValide_HorsDeSesRestrictions_403()
    {
        var donnees = await CreerDonneesAsync(c => c.AuthorizeUris = "/Capteurs");
        using var services = CreerServices(donnees.Cle);

        var exception = await Should.ThrowAsync<ApiException>(() => ListerErablieresAsync(services));

        exception.StatusCode.ShouldBe((int)HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CleValide_RouteReserveeAuxAdministrateurs_EstRefusee()
    {
        // Une clé d'API ne porte aucun rôle, contrairement à une application Entra.
        var donnees = await CreerDonneesAsync();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(CleApiHandler.EnTete, donnees.Cle);

        using var reponse = await client.GetAsync("/Admin/Customers");

        reponse.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SansCle_AucuneRequeteNEstEnvoyee()
    {
        var api = new ApiSimulee();
        using var services = CreerServices(" ", api);

        await Should.ThrowAsync<InvalidOperationException>(() => ListerErablieresAsync(services));

        api.Cles.ShouldBeEmpty();
    }

    [Fact]
    public async Task RequeteReessayee_EnvoieUneSeuleFoisLaCle()
    {
        var api = new ApiSimulee();
        var handler = new CleApiHandler(Options.Create(new CleApiOptions { Cle = "abc\n" })) { InnerHandler = api };
        using var client = new HttpClient(new RetryPolicyHandler(2, TimeSpan.Zero) { InnerHandler = handler });

        using var reponse = await client.GetAsync("https://localhost/Erablieres");

        api.Cles.Count.ShouldBe(2);
        api.Cles.ShouldAllBe(c => c.Length == 1 && c[0] == "abc");
    }

    private static Task ListerErablieresAsync(IServiceProvider services)
    {
        return services.GetRequiredService<IErabliereAPIProxy>().ErablieresAllAsync(null, null, null, null, null, null, null);
    }

    private ServiceProvider CreerServices(string cle, HttpMessageHandler? api = null)
    {
        var services = new ServiceCollection();

        services.AddErabliereAPIProxyAvecCleApi(o =>
        {
            o.BaseUrl = factory.Server.BaseAddress.ToString();
            o.Cle = cle;
        }).ConfigurePrimaryHttpMessageHandler(() => api ?? factory.Server.CreateHandler());

        return services.BuildServiceProvider();
    }

    private async Task<(string Cle, Guid IdErabliere, Guid IdCapteur)> CreerDonneesAsync(Action<ApiKey>? configurerCle = null)
    {
        using var scope = factory.Services.CreateScope();
        var depot = scope.ServiceProvider.GetRequiredService<ErabliereDbContext>();
        var (apiKey, cle) = scope.ServiceProvider.GetRequiredService<IApiKeyService>().PreparerApiKey(Guid.NewGuid(), "Client machine");
        configurerCle?.Invoke(apiKey);

        var courriel = $"{apiKey.CustomerId}@exemple.com";
        var erabliere = new Erabliere { Id = Guid.NewGuid(), Nom = $"Érablière {Guid.NewGuid()}" };
        var capteur = new Capteur { Id = Guid.NewGuid(), Nom = "Température", IdErabliere = erabliere.Id };

        depot.Customers.Add(new Customer { Id = apiKey.CustomerId, Name = "Machine", Email = courriel, UniqueName = courriel });
        depot.Erabliere.Add(erabliere);
        depot.Capteurs.Add(capteur);
        depot.CustomerErablieres.Add(new CustomerErabliere { IdCustomer = apiKey.CustomerId, IdErabliere = erabliere.Id, Access = 15 });
        depot.ApiKeys.Add(apiKey);
        await depot.SaveChangesAsync();

        return (cle, erabliere.Id.Value, capteur.Id.Value);
    }

    /// <summary>
    /// Note les clés reçues et répond 503, pour que la requête soit réessayée
    /// </summary>
    private sealed class ApiSimulee : HttpMessageHandler
    {
        public List<string[]> Cles { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Cles.Add(request.Headers.TryGetValues(CleApiHandler.EnTete, out var valeurs) ? valeurs.ToArray() : []);

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }
    }
}
