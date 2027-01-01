# ErabliereAPI.Proxy

Client proxy pour l'api ErabliereAPI.

## Generate new version

1. Get nswag studioL ```choco install nswagstudio```
2. Open the nswag file
   1. Clic on create local copy to refresh the openapi spec
   2. Clic on Generate Outputs
   3. Clic on Generate Files
   4. Close nswag studio and accept to save the nswag file
3. Run the GenerateProxy.ps1 script to edit files and code that require changes
4. Save the files nswag file
5. Update csproj version and release notes
6. Once ready, add, commit and push the changes to the repository

## How to use

```csharp
var client = new ErabliereAPIProxy("https://localhost:5001", new HttpClient());
var result = await client.ErablieresAllAsync(null, null, null, null, null, null);
```

### Avec une clé d'API

Pour un client machine (service, script, appareil). La clé agit au nom du client à qui elle appartient.

```csharp
services.AddErabliereAPIProxyAvecCleApi(o =>
{
    o.BaseUrl = configuration["ErabliereApi:BaseUrl"] ?? "";
    o.Cle = configuration["ErabliereApi:ApiKey"] ?? "";
}).AddHttpMessageHandler(() => new RetryPolicyHandler()); // optionnel
```

`IErabliereAPIProxy` s'injecte ensuite normalement. Pour un `HttpClient` déjà configuré, enregistrer `CleApiOptions` et ajouter seulement `CleApiHandler`.

| Réponse | Signification |
|---|---|
| `401` | Clé inconnue, mal formée, révoquée ou supprimée, ou route réservée à un rôle |
| `403` | Clé valide, mais hors de ses restrictions de route ou de verbe, ou sans droit sur l'érablière |

### Avec Azure AD

`AzureADClientCredentialsHandler` et `AzureADClientCreadentialsOptions` restent disponibles.
