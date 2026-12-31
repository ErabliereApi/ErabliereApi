# ErabliereAPI

## Executer

Demande .net 9.0 SKD

## Faire confiance au certificat de dev

```
dotnet dev-certs https --trust
```

## Gestion des secrets

Lister les secrets
```
dotnet user-secrets list
```

Désactiver l'authentification
```
dotnet user-secrets set USE_AUTHENTICATION false
```

## Fournisseur d'authentification

| Clé | Valeur |
|---|---|
| `AUTH_PROVIDER` | `AzureAD` (défaut) ou `Supabase` |
| `Supabase:Url` | L'url du projet, par exemple `https://<projet>.supabase.co`. Requise en mode Supabase. |

Utiliser Supabase Auth
```
dotnet user-secrets set USE_AUTHENTICATION true
dotnet user-secrets set AUTH_PROVIDER Supabase
dotnet user-secrets set Supabase:Url https://<projet>.supabase.co
```

Le projet Supabase doit utiliser des clés de signature asymétriques et exiger la confirmation du courriel (« Confirm email »). Sans cette confirmation, n'importe qui peut s'inscrire avec le courriel d'un autre et accéder à ses érablières.

Les rôles `administrateur` et `ErabliereAIUser` se donnent dans le tableau `app_metadata.roles` de l'utilisateur. Les détails sont dans [configuration.md](../.claude/_shared/configuration.md#supabase-auth).