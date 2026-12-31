using ErabliereApi.Depot.Sql;
using ErabliereApi.Donnees;
using ErabliereApi.Extensions;
using ErabliereApi.Integration.Test.ApplicationFactory;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.Swagger;
using System;
using System.Linq.Expressions;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ErabliereApi.Integration.Test;

public class SupabaseAuthTest : IClassFixture<SupabaseApplicationFactory<Startup>>
{
    private const string RouteProtegee = "/Customers/me";
    private const string RouteAdmin = "/Admin/Customers";

    private readonly SupabaseApplicationFactory<Startup> _factory;

    public SupabaseAuthTest(SupabaseApplicationFactory<Startup> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task JetonValide_CreeUnCustomerSupabaseEnMinuscules()
    {
        var courriel = NouveauCourriel();

        var response = await EnvoyerAsync(HttpMethod.Get, RouteProtegee, _factory.CreerJeton(courriel.ToUpperInvariant()));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(SupabaseApplicationFactory<Startup>.Emetteur + "/.well-known/jwks.json", _factory.Jwks.DerniereAdresse?.ToString());

        var customer = await LireCustomerAsync(c => c.UniqueName == courriel);

        Assert.NotNull(customer);
        Assert.Equal(courriel, customer.Email);
        Assert.Equal("Supabase", customer.AccountType);
    }

    [Fact]
    public async Task SansJeton_401()
    {
        var response = await _factory.CreateClient().GetAsync(RouteProtegee);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task MauvaisEmetteur_401()
    {
        await AssertRefuseAsync(c => _factory.CreerJeton(c, emetteur: "https://autre-projet.supabase.co/auth/v1"));
    }

    [Fact]
    public async Task MauvaiseAudience_401()
    {
        await AssertRefuseAsync(c => _factory.CreerJeton(c, audience: "anon"));
    }

    [Fact]
    public async Task JetonExpire_401()
    {
        await AssertRefuseAsync(c => _factory.CreerJeton(c, expiration: DateTime.UtcNow.AddHours(-1)));
    }

    [Fact]
    public async Task CleInconnue_401()
    {
        var autreCle = SupabaseApplicationFactory<Startup>.CreerCle("cle-inconnue");

        await AssertRefuseAsync(c => _factory.CreerJeton(c, signature: new SigningCredentials(autreCle, SecurityAlgorithms.EcdsaSha256)));
    }

    [Fact]
    public async Task SecretPartageHS256_401()
    {
        var secret = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32)) { KeyId = "cle-de-test" };

        await AssertRefuseAsync(c => _factory.CreerJeton(c, signature: new SigningCredentials(secret, SecurityAlgorithms.HmacSha256)));
    }

    [Theory]
    [InlineData(null, RouteProtegee)]
    [InlineData("", RouteProtegee)]
    [InlineData("   ", RouteProtegee)]
    // Une route anonyme passe aussi par EnsureCustomerExist
    [InlineData(null, "/Erablieres")]
    public async Task SansCourriel_401_SansCreerDeCustomer(string? courriel, string route)
    {
        var sub = Guid.NewGuid().ToString();

        var response = await EnvoyerAsync(HttpMethod.Get, route, _factory.CreerJeton(courriel, sub: sub));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        // La base en mémoire est partagée avec les autres classes de test : compter les
        // Customer serait instable, on cherche donc celui qu'un repli sur sub aurait créé.
        Assert.Null(await LireCustomerAsync(c => c.UniqueName == sub || c.Email == sub));
    }

    [Fact]
    public async Task UtilisateurAnonyme_401()
    {
        await AssertRefuseAsync(c => _factory.CreerJeton(c, anonyme: true));
    }

    [Fact]
    public async Task RoleAdministrateurPresent_200()
    {
        var jeton = _factory.CreerJeton(NouveauCourriel(), roles: ["autre", "administrateur"]);

        var response = await EnvoyerAsync(HttpMethod.Get, RouteAdmin, jeton);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task RoleAdministrateurAbsent_403()
    {
        var sansRoles = await EnvoyerAsync(HttpMethod.Get, RouteAdmin, _factory.CreerJeton(NouveauCourriel()));
        var autreRole = await EnvoyerAsync(HttpMethod.Get, RouteAdmin, _factory.CreerJeton(NouveauCourriel(), roles: ["ErabliereAIUser"]));

        Assert.Equal(HttpStatusCode.Forbidden, sansRoles.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, autreRole.StatusCode);
    }

    [Fact]
    public async Task RoleDansUserMetadata_EstIgnore_403()
    {
        var jeton = _factory.CreerJeton(NouveauCourriel(), rolesUserMetadata: ["administrateur"]);

        var response = await EnvoyerAsync(HttpMethod.Get, RouteAdmin, jeton);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task RoleErabliereAIUser_DonneAccesAuxConversations()
    {
        const string route = "/ErabliereAI/Conversations";

        var avecRole = await EnvoyerAsync(HttpMethod.Get, route, _factory.CreerJeton(NouveauCourriel(), roles: ["ErabliereAIUser"]));
        var sansRole = await EnvoyerAsync(HttpMethod.Get, route, _factory.CreerJeton(NouveauCourriel()));

        Assert.Equal(HttpStatusCode.OK, avecRole.StatusCode);
        // Un 200 en html viendrait du repli vers l'application Angular, pas du contrôleur
        Assert.Equal("application/json", avecRole.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.Forbidden, sansRole.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CustomerExistant_RetrouveParCourriel_AccedeASesErablieres(bool uniqueNameDifferent)
    {
        var courriel = NouveauCourriel();
        // La casse d'origine est celle qu'AzureAD a pu inscrire
        var courrielOriginal = courriel.Replace("utilisateur", "Utilisateur");
        var idCustomer = await AjouterCustomerAsync(courrielOriginal, uniqueNameDifferent ? Guid.NewGuid().ToString() : courrielOriginal);
        var nom = await AjouterErabliereAsync(idCustomer);

        var response = await EnvoyerAsync(HttpMethod.Get, "/Erablieres", _factory.CreerJeton(courriel));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(nom, await response.Content.ReadAsStringAsync());

        var customer = await LireCustomerAsync(c => c.Id == idCustomer);

        Assert.NotNull(customer);
        Assert.Equal(courriel, customer.UniqueName);
        Assert.Equal("AzureAD,Supabase", customer.AccountType);

        // Un autre utilisateur ne voit pas cette érablière privée
        var autre = await EnvoyerAsync(HttpMethod.Get, "/Erablieres", _factory.CreerJeton(NouveauCourriel()));

        Assert.Equal(HttpStatusCode.OK, autre.StatusCode);
        Assert.DoesNotContain(nom, await autre.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("""{"mailer_autoconfirm":true}""", HttpStatusCode.OK, HttpStatusCode.Forbidden)]
    // Dans le doute, le rattachement est refusé
    [InlineData("{}", HttpStatusCode.OK, HttpStatusCode.ServiceUnavailable)]
    [InlineData("pas du json", HttpStatusCode.OK, HttpStatusCode.ServiceUnavailable)]
    [InlineData("""{"mailer_autoconfirm":false}""", HttpStatusCode.InternalServerError, HttpStatusCode.ServiceUnavailable)]
    public async Task ConfirmationDuCourrielNonGarantie_RefuseLeRattachement(string reponse, HttpStatusCode statut, HttpStatusCode attendu)
    {
        var courriel = NouveauCourriel();
        var idCustomer = await AjouterCustomerAsync(courriel, courriel);
        var nom = await AjouterErabliereAsync(idCustomer);
        var jeton = _factory.CreerJeton(courriel);

        try
        {
            _factory.Settings.Reponse = reponse;
            _factory.Settings.Statut = statut;

            var refus = await EnvoyerAsync(HttpMethod.Get, "/Erablieres", jeton);

            Assert.Equal(attendu, refus.StatusCode);
            Assert.DoesNotContain(nom, await refus.Content.ReadAsStringAsync());
            Assert.Equal("AzureAD", (await LireCustomerAsync(c => c.Id == idCustomer))?.AccountType);
        }
        finally
        {
            _factory.Settings.Reponse = SupabaseApplicationFactory<Startup>.SettingsHandler.ConfirmationExigee;
            _factory.Settings.Statut = HttpStatusCode.OK;
        }

        // Une fois le réglage corrigé, le même utilisateur est rattaché
        var acces = await EnvoyerAsync(HttpMethod.Get, "/Erablieres", jeton);

        Assert.Equal(HttpStatusCode.OK, acces.StatusCode);
        Assert.Contains(nom, await acces.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ConfirmationDuCourrielDesactivee_RefuseLaCreation()
    {
        var courriel = NouveauCourriel();

        try
        {
            _factory.Settings.Reponse = """{"mailer_autoconfirm":true}""";

            var response = await EnvoyerAsync(HttpMethod.Get, RouteProtegee, _factory.CreerJeton(courriel));

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Null(await LireCustomerAsync(c => c.Email == courriel));
        }
        finally
        {
            _factory.Settings.Reponse = SupabaseApplicationFactory<Startup>.SettingsHandler.ConfirmationExigee;
        }
    }

    [Fact]
    public async Task CustomerEnCacheAvantSupabase_EstRattache()
    {
        var courriel = NouveauCourriel();
        var idCustomer = await AjouterCustomerAsync(courriel, courriel);
        var ancien = await LireCustomerAsync(c => c.Id == idCustomer);

        await _factory.Services.GetRequiredService<IDistributedCache>().SetAsync($"Customer_{courriel}", ancien!, CancellationToken.None);

        var response = await EnvoyerAsync(HttpMethod.Get, RouteProtegee, _factory.CreerJeton(courriel));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("AzureAD,Supabase", (await LireCustomerAsync(c => c.Id == idCustomer))?.AccountType);
    }

    [Fact]
    public async Task CustomerSansUniqueName_NestPasAttribueAUnAutreCourriel()
    {
        var courriel = NouveauCourriel();
        var idCustomer = await AjouterCustomerAsync(courriel, "");

        var autre = await EnvoyerAsync(HttpMethod.Get, RouteProtegee, _factory.CreerJeton(NouveauCourriel()));

        Assert.Equal(HttpStatusCode.OK, autre.StatusCode);
        Assert.Equal("", (await LireCustomerAsync(c => c.Id == idCustomer))?.UniqueName);

        await EnvoyerAsync(HttpMethod.Get, RouteProtegee, _factory.CreerJeton(courriel));

        Assert.Equal(courriel, (await LireCustomerAsync(c => c.Id == idCustomer))?.UniqueName);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SupprimerCleApiDUnAutre_ExigeLeRoleAdministrateur(bool administrateur)
    {
        var idProprietaire = await AjouterCustomerAsync(NouveauCourriel(), Guid.NewGuid().ToString());
        var courriel = NouveauCourriel();
        await AjouterCustomerAsync(courriel, courriel);
        var idCle = Guid.NewGuid();

        using (var scope = _factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<ErabliereDbContext>();
            context.ApiKeys.Add(new ApiKey { Id = idCle, Key = idCle.ToString(), CustomerId = idProprietaire });
            await context.SaveChangesAsync();
        }

        var jeton = _factory.CreerJeton(courriel, roles: administrateur ? ["administrateur"] : null);

        var response = await EnvoyerAsync(HttpMethod.Delete, $"/access/ApiKey/{idCle}", jeton);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        using var verification = _factory.Services.CreateScope();
        var existe = await verification.ServiceProvider.GetRequiredService<ErabliereDbContext>().ApiKeys.AnyAsync(k => k.Id == idCle);

        Assert.Equal(!administrateur, existe);
    }

    [Fact]
    public void Swagger_ProposeUnSchemaBearerSimple()
    {
        // Sans passer par http : le document servi est conservé dans une cache statique
        // partagée entre les fabriques de test.
        using var scope = _factory.Services.CreateScope();
        var document = scope.ServiceProvider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");

        var schemas = document.Components?.SecuritySchemes;

        Assert.NotNull(schemas);
        Assert.False(schemas.ContainsKey("oauth2"));
        Assert.Equal(SecuritySchemeType.Http, schemas["Bearer"].Type);
        Assert.Equal("bearer", schemas["Bearer"].Scheme);
    }

    private static string NouveauCourriel() => $"utilisateur-{Guid.NewGuid():N}@exemple.com";

    private async Task AssertRefuseAsync(Func<string, string> creerJeton)
    {
        var courriel = NouveauCourriel();

        var response = await EnvoyerAsync(HttpMethod.Get, RouteProtegee, creerJeton(courriel));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(await LireCustomerAsync(c => c.Email == courriel));
    }

    private async Task<HttpResponseMessage> EnvoyerAsync(HttpMethod methode, string route, string jeton)
    {
        using var request = new HttpRequestMessage(methode, route);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jeton);

        return await _factory.CreateClient().SendAsync(request);
    }

    private async Task<Customer?> LireCustomerAsync(Expression<Func<Customer, bool>> filtre)
    {
        using var scope = _factory.Services.CreateScope();

        return await scope.ServiceProvider.GetRequiredService<ErabliereDbContext>()
            .Customers.AsNoTracking().SingleOrDefaultAsync(filtre);
    }

    private async Task<Guid> AjouterCustomerAsync(string courriel, string uniqueName)
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ErabliereDbContext>();

        var customer = context.Customers.Add(new Customer
        {
            Id = Guid.NewGuid(),
            Name = "Client existant",
            Email = courriel,
            UniqueName = uniqueName,
            AccountType = "AzureAD",
            AcceptTermsAt = DateTimeOffset.Now
        }).Entity;

        await context.SaveChangesAsync();

        return customer.Id!.Value;
    }

    private async Task<string> AjouterErabliereAsync(Guid idCustomer)
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ErabliereDbContext>();
        var nom = $"Érablière {Guid.NewGuid():N}"[..40];
        var id = Guid.NewGuid();

        context.Erabliere.Add(new Erabliere { Id = id, Nom = nom, IsPublic = false });
        context.CustomerErablieres.Add(new CustomerErabliere { IdCustomer = idCustomer, IdErabliere = id, Access = 15 });

        await context.SaveChangesAsync();

        // L'accent peut être échappé dans le JSON : la partie unique suffit
        return nom["Érablière ".Length..];
    }
}
