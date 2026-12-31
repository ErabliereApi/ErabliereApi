using ErabliereApi.Authorization.Policies.Handlers;
using ErabliereApi.Authorization.Policies.Requirements;
using ErabliereApi.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using Xunit;

namespace ErabliereApi.Test.Extension;

public class AuthenticationExtensionTest
{
    private const string Emetteur = "https://projet.supabase.co/auth/v1";

    [Theory]
    [InlineData(null, "AzureAD")]
    [InlineData("", "AzureAD")]
    [InlineData("azuread", "AzureAD")]
    [InlineData("supabase", "Supabase")]
    public void FournisseurAuthentification_AzureADParDefaut(string? valeur, string attendu)
    {
        Assert.Equal(attendu, CreerConfig("AUTH_PROVIDER", valeur).GetFournisseurAuthentification());
    }

    [Fact]
    public void FournisseurAuthentification_ValeurInconnue_LeveUneException()
    {
        Assert.Throws<InvalidOperationException>(() => CreerConfig("AUTH_PROVIDER", "Supabse").GetFournisseurAuthentification());
    }

    [Theory]
    [InlineData("https://projet.supabase.co", Emetteur)]
    [InlineData("https://projet.supabase.co/", Emetteur)]
    [InlineData("http://127.0.0.1:54321", "http://127.0.0.1:54321/auth/v1")]
    public void EmetteurSupabase_UrlValide(string url, string attendu)
    {
        Assert.Equal(attendu, CreerConfig("Supabase:Url", url).GetEmetteurSupabase());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("projet.supabase.co")]
    [InlineData("http://projet.supabase.co")]
    public void EmetteurSupabase_UrlInvalide_LeveUneException(string? url)
    {
        Assert.Throws<InvalidOperationException>(() => CreerConfig("Supabase:Url", url).GetEmetteurSupabase());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("sb_secret_abc")]
    public void ClePubliableSupabase_AbsenteOuSecrete_LeveUneException(string? cle)
    {
        Assert.Throws<InvalidOperationException>(() => CreerConfig("Supabase:PublishableKey", cle).GetClePubliableSupabase());
    }

    [Theory]
    [InlineData(Emetteur, true)]
    [InlineData("https://autre.supabase.co/auth/v1", false)]
    [InlineData(null, false)]
    public async Task TenantIdPrincipal_Supabase_ExigeLEmetteur(string? emetteur, bool attendu)
    {
        Assert.Equal(attendu, await EvaluerAsync(new TenantIdRequirement("", Emetteur), "iss", emetteur));
    }

    [Theory]
    [InlineData("tenant", true)]
    [InlineData("autre", false)]
    [InlineData(null, true)]
    public async Task TenantIdPrincipal_AzureAD_ComportementInchange(string? tenant, bool attendu)
    {
        Assert.Equal(attendu, await EvaluerAsync(new TenantIdRequirement("tenant"), TenantIdRequirement.TenantIDClaimIdentifier, tenant));
    }

    private static async Task<bool> EvaluerAsync(TenantIdRequirement requirement, string type, string? valeur)
    {
        var identity = new ClaimsIdentity("test");

        if (valeur != null)
        {
            identity.AddClaim(new Claim(type, valeur));
        }

        var context = new AuthorizationHandlerContext([requirement], new ClaimsPrincipal(identity), null);

        await new TenantIdHandler().HandleAsync(context);

        return context.HasSucceeded;
    }

    private static IConfiguration CreerConfig(string cle, string? valeur)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [cle] = valeur })
            .Build();
    }
}
