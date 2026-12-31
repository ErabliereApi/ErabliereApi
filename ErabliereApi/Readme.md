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
| `Supabase:PublishableKey` | La clé publiable du projet (`sb_publishable_…`), sans danger à exposer. Requise en mode Supabase. |

Utiliser Supabase Auth
```
dotnet user-secrets set USE_AUTHENTICATION true
dotnet user-secrets set AUTH_PROVIDER Supabase
dotnet user-secrets set Supabase:Url https://<projet>.supabase.co
dotnet user-secrets set Supabase:PublishableKey <clé publiable>
```

Le projet Supabase doit utiliser des clés de signature asymétriques et exiger la confirmation du courriel (« Confirm email »). Sans cette confirmation, n'importe qui peut s'inscrire avec le courriel d'un autre et accéder à ses érablières : l'API vérifie donc ce réglage avant de rattacher un compte existant ou d'en créer un, et refuse s'il est désactivé ou illisible. Les comptes Supabase créés pendant qu'il était désactivé restent confirmés : activez le réglage, supprimez ces comptes, puis seulement après passez l'API à `AUTH_PROVIDER=Supabase`.

Les rôles `administrateur` et `ErabliereAIUser` se donnent dans le tableau `app_metadata.roles` de l'utilisateur. Les détails sont dans [configuration.md](../.claude/_shared/configuration.md#supabase-auth).