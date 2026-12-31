using ErabliereApi.Extensions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ErabliereApi.Integration.Test.ApplicationFactory;

/// <summary>
/// Démarre l'API avec AUTH_PROVIDER=Supabase. Les jetons sont signés avec une clé ES256 générée
/// localement, dont la partie publique est servie à la place du JWKS du projet Supabase.
/// </summary>
public class SupabaseApplicationFactory<TStartup> : ErabliereApiApplicationFactory<TStartup> where TStartup : class
{
    public const string SupabaseUrl = "https://projet-de-test.supabase.co";
    public const string Emetteur = SupabaseUrl + "/auth/v1";

    private readonly ECDsaSecurityKey _cle = CreerCle("cle-de-test");

    public JwksHandler Jwks { get; }

    public SupabaseApplicationFactory()
    {
        Jwks = new JwksHandler(_cle);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        var config = new Dictionary<string, string?>
        {
            { "USE_AUTHENTICATION", "true" },
            { "AUTH_PROVIDER", "Supabase" },
            // La barre oblique finale ne doit pas se retrouver dans l'émetteur
            { "Supabase:Url", SupabaseUrl + "/" }
        };

        builder.UseConfiguration(new ConfigurationBuilder().AddInMemoryCollection(config).Build())
               .ConfigureAppConfiguration(app => app.AddInMemoryCollection(config));

        builder.ConfigureServices(services =>
        {
            services.AddHttpClient(SupabaseAuthenticationExtension.JwksHttpClient)
                    .ConfigurePrimaryHttpMessageHandler(() => Jwks);
        });
    }

    public static ECDsaSecurityKey CreerCle(string id)
    {
        return new ECDsaSecurityKey(ECDsa.Create(ECCurve.NamedCurves.nistP256)) { KeyId = id };
    }

    /// <summary>
    /// Crée un jeton de même forme que ceux de Supabase Auth
    /// </summary>
    public string CreerJeton(
        string? courriel,
        string[]? roles = null,
        string emetteur = Emetteur,
        string audience = "authenticated",
        bool anonyme = false,
        string[]? rolesUserMetadata = null,
        SigningCredentials? signature = null,
        DateTime? expiration = null,
        string? sub = null)
    {
        var appMetadata = new Dictionary<string, object> { ["provider"] = "email" };

        if (roles != null)
        {
            appMetadata["roles"] = roles;
        }

        var claims = new Dictionary<string, object>
        {
            ["sub"] = sub ?? Guid.NewGuid().ToString(),
            ["role"] = "authenticated",
            ["is_anonymous"] = anonyme,
            ["app_metadata"] = appMetadata,
            ["user_metadata"] = new Dictionary<string, object> { ["roles"] = rolesUserMetadata ?? [] }
        };

        if (courriel != null)
        {
            claims["email"] = courriel;
        }

        var expire = expiration ?? DateTime.UtcNow.AddHours(1);

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = emetteur,
            Audience = audience,
            IssuedAt = expire.AddHours(-1),
            NotBefore = expire.AddHours(-1),
            Expires = expire,
            Claims = claims,
            SigningCredentials = signature ?? new SigningCredentials(_cle, SecurityAlgorithms.EcdsaSha256)
        });
    }

    /// <summary>
    /// Sert la clé publique et conserve l'adresse demandée
    /// </summary>
    public sealed class JwksHandler(ECDsaSecurityKey cle) : HttpMessageHandler
    {
        public Uri? DerniereAdresse { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            DerniereAdresse = request.RequestUri;

            var parametres = cle.ECDsa.ExportParameters(includePrivateParameters: false);

            var json = JsonSerializer.Serialize(new
            {
                keys = new[]
                {
                    new
                    {
                        kty = "EC",
                        crv = "P-256",
                        alg = "ES256",
                        use = "sig",
                        kid = cle.KeyId,
                        x = Base64UrlEncoder.Encode(parametres.Q.X),
                        y = Base64UrlEncoder.Encode(parametres.Q.Y)
                    }
                }
            });

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }
}
