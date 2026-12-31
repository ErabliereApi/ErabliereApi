using System.Text.Json;
using ErabliereApi.Extensions;

namespace ErabliereApi.Services.Users;

/// <summary>
/// Vérifie que le projet Supabase exige la confirmation des courriels (« Confirm email »).
///
/// Le courriel donne accès au Customer existant qui le porte, et le jeton ne dit pas s'il a été
/// confirmé. Sans ce réglage, n'importe qui pourrait s'inscrire avec le courriel d'un autre.
/// </summary>
public class VerificationCourrielSupabase
{
    /// <summary>
    /// Nom du client http utilisé pour lire les paramètres publics de Supabase Auth
    /// </summary>
    public const string SettingsHttpClient = "SupabaseSettings";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _config;
    private readonly ILogger<VerificationCourrielSupabase> _logger;

    /// <summary>
    /// Constructeur par initialisation
    /// </summary>
    public VerificationCourrielSupabase(IHttpClientFactory httpClientFactory, IConfiguration config, ILogger<VerificationCourrielSupabase> logger)
    {
        _httpClientFactory = httpClientFactory;
        _config = config;
        _logger = logger;
    }

    /// <summary>
    /// Lève une exception si les courriels sont confirmés automatiquement, ou si le réglage
    /// ne peut pas être lu : dans le doute, le rattachement ou la création est refusé.
    /// </summary>
    /// <exception cref="RattachementRefuseException"></exception>
    public async Task ExigerConfirmationAsync(CancellationToken token)
    {
        bool confirmationAutomatique;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{_config.GetEmetteurSupabase()}/settings");
            request.Headers.Add("apikey", _config.GetClePubliableSupabase());

            using var response = await _httpClientFactory.CreateClient(SettingsHttpClient).SendAsync(request, token);
            response.EnsureSuccessStatusCode();

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));

            // GetProperty et GetBoolean lèvent une exception si le champ manque ou change de type
            confirmationAutomatique = document.RootElement.GetProperty("mailer_autoconfirm").GetBoolean();
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            _logger.LogError(ex, "Impossible de vérifier que Supabase exige la confirmation des courriels. Le rattachement et la création de comptes sont refusés.");

            throw new RattachementRefuseException(
                StatusCodes.Status503ServiceUnavailable,
                "Ce courriel ne peut pas être vérifié pour le moment. Réessayez plus tard.");
        }

        if (confirmationAutomatique)
        {
            _logger.LogCritical("« Confirm email » est désactivé dans le projet Supabase. Le rattachement et la création de comptes sont refusés. Activez le réglage, puis supprimez les comptes Supabase créés pendant qu'il était désactivé : ils restent confirmés.");

            throw new RattachementRefuseException(
                StatusCodes.Status403Forbidden,
                "Ce courriel ne peut pas être vérifié. Contactez l'administrateur.");
        }
    }
}
