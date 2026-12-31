using System.Security.Claims;
using System.Text.Json;
using ErabliereApi.Services.Users;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace ErabliereApi.Extensions;

/// <summary>
/// Configuration de l'authentification par les jetons d'accès de Supabase Auth
/// </summary>
public static class SupabaseAuthenticationExtension
{
    /// <summary>
    /// Clé de configuration de l'url du projet Supabase
    /// </summary>
    public const string SupabaseUrl = "Supabase:Url";

    /// <summary>
    /// Clé de configuration de la clé publiable du projet Supabase
    /// </summary>
    public const string SupabasePublishableKey = "Supabase:PublishableKey";

    /// <summary>
    /// Nom du client http utilisé pour obtenir les clés publiques de Supabase
    /// </summary>
    public const string JwksHttpClient = "SupabaseJwks";

    private const string Audience = "authenticated";

    /// <summary>
    /// Obtient l'émetteur attendu des jetons Supabase, soit <c>&lt;Supabase:Url&gt;/auth/v1</c>
    /// </summary>
    /// <exception cref="InvalidOperationException">L'url est absente, invalide ou n'utilise pas https</exception>
    public static string GetEmetteurSupabase(this IConfiguration config)
    {
        var url = config[SupabaseUrl]?.Trim();

        if (string.IsNullOrEmpty(url))
        {
            throw new InvalidOperationException(
                $"La clé '{SupabaseUrl}' est requise lorsque '{FournisseurAuthentificationExtension.AUTH_PROVIDER}' est à '{FournisseurAuthentificationExtension.Supabase}'.");
        }

        // http n'est accepté que pour la pile locale de la CLI Supabase : les clés publiques
        // obtenues en clair sur le réseau pourraient être remplacées.
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            !(uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
        {
            throw new InvalidOperationException(
                $"La clé '{SupabaseUrl}' doit être une url https absolue, par exemple https://<projet>.supabase.co.");
        }

        return $"{url.TrimEnd('/')}/auth/v1";
    }

    /// <summary>
    /// Obtient la clé publiable du projet, qui sert à lire les paramètres publics de Supabase Auth
    /// </summary>
    /// <exception cref="InvalidOperationException">La clé est absente, ou c'est une clé secrète</exception>
    public static string GetClePubliableSupabase(this IConfiguration config)
    {
        var cle = config[SupabasePublishableKey]?.Trim();

        if (string.IsNullOrEmpty(cle))
        {
            throw new InvalidOperationException(
                $"La clé '{SupabasePublishableKey}' est requise lorsque '{FournisseurAuthentificationExtension.AUTH_PROVIDER}' est à '{FournisseurAuthentificationExtension.Supabase}'.");
        }

        if (cle.StartsWith("sb_secret_", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"La clé '{SupabasePublishableKey}' contient une clé secrète. Utilisez la clé publiable (sb_publishable_...).");
        }

        return cle;
    }

    /// <summary>
    /// Ajoute la validation des jetons Supabase, signés avec les clés asymétriques du projet
    /// </summary>
    public static IServiceCollection AddSupabaseAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var emetteur = configuration.GetEmetteurSupabase();

        // Une clé manquante doit arrêter le démarrage, pas le premier rattachement.
        configuration.GetClePubliableSupabase();

        services.AddHttpClient(JwksHttpClient);
        services.AddHttpClient(VerificationCourrielSupabase.SettingsHttpClient, client => client.Timeout = TimeSpan.FromSeconds(10));
        services.AddTransient<VerificationCourrielSupabase>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer(options =>
                {
                    options.MapInboundClaims = false;
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidIssuer = emetteur,
                        ValidateAudience = true,
                        ValidAudience = Audience,
                        ValidateLifetime = true,
                        ValidateIssuerSigningKey = true,
                        // Les algorithmes asymétriques de Supabase. Le secret partagé HS256 est exclu.
                        ValidAlgorithms = [SecurityAlgorithms.EcdsaSha256, SecurityAlgorithms.RsaSha256],
                        NameClaimType = "email",
                        RoleClaimType = ClaimTypes.Role
                    };
                    options.Events = new JwtBearerEvents
                    {
                        OnTokenValidated = context =>
                        {
                            AjouterRoles(context.Principal);

                            return Task.CompletedTask;
                        }
                    };
                });

        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
                .Configure<IHttpClientFactory>((options, httpClientFactory) =>
                {
                    options.ConfigurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                        $"{emetteur}/.well-known/jwks.json",
                        new JwksConfigurationRetriever(emetteur),
                        new JwksDocumentRetriever(httpClientFactory))
                    {
                        // Même durée que le cache de Supabase, pour qu'une clé révoquée
                        // ne reste pas acceptée pendant les 12 heures par défaut.
                        AutomaticRefreshInterval = TimeSpan.FromMinutes(10)
                    };
                });

        return services;
    }

    /// <summary>
    /// Convertit le tableau <c>app_metadata.roles</c> en claims de rôle.
    ///
    /// <c>user_metadata</c> n'est volontairement jamais lu : l'utilisateur peut le modifier lui-même.
    /// </summary>
    private static void AjouterRoles(ClaimsPrincipal? principal)
    {
        if (principal?.Identity is not ClaimsIdentity identity)
        {
            return;
        }

        var appMetadata = identity.FindFirst("app_metadata")?.Value;

        if (string.IsNullOrWhiteSpace(appMetadata))
        {
            return;
        }

        try
        {
            using var document = JsonDocument.Parse(appMetadata);

            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("roles", out var roles) ||
                roles.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (var role in roles.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.String))
            {
                identity.AddClaim(new Claim(identity.RoleClaimType, role.GetString() ?? ""));
            }
        }
        catch (JsonException)
        {
            // Une claim app_metadata illisible ne donne aucun rôle.
        }
    }

    /// <summary>
    /// Télécharge le JWKS avec un client http renouvelé à chaque appel
    /// </summary>
    private sealed class JwksDocumentRetriever(IHttpClientFactory httpClientFactory) : IDocumentRetriever
    {
        public Task<string> GetDocumentAsync(string address, CancellationToken cancel)
        {
            var retriever = new HttpDocumentRetriever(httpClientFactory.CreateClient(JwksHttpClient))
            {
                // L'url a été validée au démarrage : https, ou http vers la machine locale.
                RequireHttps = !new Uri(address).IsLoopback
            };

            return retriever.GetDocumentAsync(address, cancel);
        }
    }

    /// <summary>
    /// Construit la configuration de validation à partir du JWKS, le seul document
    /// que Supabase documente pour la vérification des jetons.
    /// </summary>
    private sealed class JwksConfigurationRetriever(string emetteur) : IConfigurationRetriever<OpenIdConnectConfiguration>
    {
        public async Task<OpenIdConnectConfiguration> GetConfigurationAsync(string address, IDocumentRetriever retriever, CancellationToken cancel)
        {
            var jwks = new JsonWebKeySet(await retriever.GetDocumentAsync(address, cancel));

            var configuration = new OpenIdConnectConfiguration
            {
                Issuer = emetteur,
                JwksUri = address,
                JsonWebKeySet = jwks
            };

            foreach (var cle in jwks.GetSigningKeys())
            {
                configuration.SigningKeys.Add(cle);
            }

            if (configuration.SigningKeys.Count == 0)
            {
                throw new InvalidOperationException(
                    $"Aucune clé publique à l'adresse {address}. Le projet Supabase doit utiliser des clés de signature asymétriques.");
            }

            return configuration;
        }
    }
}
