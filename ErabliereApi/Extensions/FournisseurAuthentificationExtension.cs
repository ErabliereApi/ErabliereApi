using static System.StringComparison;

namespace ErabliereApi.Extensions;

/// <summary>
/// Méthodes d'extension de <see cref="IConfiguration"/> pour connaître le fournisseur d'authentification actif
/// </summary>
public static class FournisseurAuthentificationExtension
{
    /// <summary>
    /// Clé de configuration du fournisseur d'authentification
    /// </summary>
    public const string AUTH_PROVIDER = "AUTH_PROVIDER";

    /// <summary>
    /// Microsoft Entra ID (Azure AD), le fournisseur par défaut
    /// </summary>
    public const string AzureAD = "AzureAD";

    /// <summary>
    /// Supabase Auth
    /// </summary>
    public const string Supabase = "Supabase";

    /// <summary>
    /// Obtient le fournisseur d'authentification actif : <see cref="AzureAD"/> ou <see cref="Supabase"/>.
    /// Le nom retourné est aussi celui inscrit dans <c>Customer.AccountType</c>.
    /// </summary>
    /// <exception cref="InvalidOperationException">La valeur configurée n'est pas reconnue</exception>
    public static string GetFournisseurAuthentification(this IConfiguration config)
    {
        var valeur = config[AUTH_PROVIDER]?.Trim();

        if (string.IsNullOrEmpty(valeur) || string.Equals(valeur, AzureAD, OrdinalIgnoreCase))
        {
            return AzureAD;
        }

        if (string.Equals(valeur, Supabase, OrdinalIgnoreCase))
        {
            return Supabase;
        }

        throw new InvalidOperationException(
            $"La valeur '{valeur}' de la clé '{AUTH_PROVIDER}' n'est pas reconnue. Les valeurs possibles sont '{AzureAD}' et '{Supabase}'.");
    }

    /// <summary>
    /// Indique si Supabase Auth est le fournisseur d'authentification actif
    /// </summary>
    public static bool IsSupabaseAuth(this IConfiguration config)
    {
        return config.GetFournisseurAuthentification() == Supabase;
    }
}
