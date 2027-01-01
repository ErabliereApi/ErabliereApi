using Microsoft.Extensions.Options;

namespace ErabliereAPI.Proxy;

/// <summary>
/// Ajoute la clé d'API à chaque requête envoyée à ErabliereAPI
/// </summary>
public class CleApiHandler : DelegatingHandler
{
    /// <summary>
    /// Nom de l'en-tête HTTP lu par ErabliereAPI
    /// </summary>
    public const string EnTete = "X-ErabliereApi-ApiKey";

    private readonly IOptions<CleApiOptions> _options;

    public CleApiHandler(IOptions<CleApiOptions> options)
    {
        _options = options;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // Une clé lue d'un fichier se termine souvent par un saut de ligne, interdit dans un en-tête.
        var cle = _options.Value.Cle?.Trim();

        if (string.IsNullOrEmpty(cle))
        {
            // Sans en-tête, l'API traiterait l'appel comme anonyme et ne retournerait que les données publiques.
            throw new InvalidOperationException(
                $"Aucune clé d'API n'est configurée. La propriété {nameof(CleApiOptions)}.{nameof(CleApiOptions.Cle)} est requise.");
        }

        // RetryPolicyHandler renvoie la même requête : sans le retrait, l'en-tête aurait deux valeurs.
        request.Headers.Remove(EnTete);
        request.Headers.Add(EnTete, cle);

        return base.SendAsync(request, cancellationToken);
    }
}
