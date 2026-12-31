namespace ErabliereApi.Services.Users;

/// <summary>
/// Aucun Customer n'a pu être rattaché à l'utilisateur authentifié, ni créé pour lui
/// </summary>
public class RattachementRefuseException : Exception
{
    /// <summary>
    /// Constructeur par initialisation
    /// </summary>
    /// <param name="statusCode">Le code http à retourner</param>
    /// <param name="message">Le message à retourner à l'utilisateur</param>
    public RattachementRefuseException(int statusCode, string message) : base(message)
    {
        StatusCode = statusCode;
    }

    /// <summary>
    /// Le code http à retourner
    /// </summary>
    public int StatusCode { get; }
}
