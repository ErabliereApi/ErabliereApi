namespace ErabliereAPI.Proxy;

/// <summary>
/// Options d'un client qui s'authentifie avec une clé d'API
/// </summary>
public class CleApiOptions
{
    /// <summary>
    /// L'adresse de base d'ErabliereAPI
    /// </summary>
    public string BaseUrl { get; set; } = "";

    /// <summary>
    /// La clé d'API, telle que remise à sa création
    /// </summary>
    public string Cle { get; set; } = "";
}
