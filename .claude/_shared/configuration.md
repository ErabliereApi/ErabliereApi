# Configuration

Nearly every feature is toggled by a **string-compared** config value (`"true"` / `"false"`, not
booleans) read in `ErabliereApi/Startup.cs` and `ErabliereApi/Extensions/ServiceCollectionExtension.cs`.

## The toggles that change behaviour most

| Variable | Effect |
|---|---|
| `USE_AUTHENTICATION` | Turns auth on/off. Locally: `dotnet user-secrets set USE_AUTHENTICATION false`. |
| `AUTH_PROVIDER` | `AzureAD` (default) or `Supabase`. Any other value stops the startup. See [Supabase Auth](#supabase-auth). |
| `Supabase:Url` | Project URL, e.g. `https://<projet>.supabase.co` (`Supabase__Url` as an environment variable). Required with `AUTH_PROVIDER=Supabase`; `http` is accepted for loopback only. |
| `Supabase:PublishableKey` | The project's publishable key (`sb_publishable_…`), safe to expose. Required with `AUTH_PROVIDER=Supabase`: it is only used to read the public settings of Supabase Auth. A secret key (`sb_secret_…`) stops the startup. |
| `USE_SQL` | `false` runs fully in-memory — no persistence, handy for dev. |
| `SQL_CONNEXION_STRING` | The connection string when `USE_SQL=true`. |
| `SQL_USE_STARTUP_MIGRATION` | `true` applies migrations at API startup. |
| `USE_CORS`, `USE_HSTS` | Transport-level toggles. Note CORS strips the `x-ddr`/`x-dde` headers. |
| `USE_SECURITY_HEADERS` | `true` by default. `SecurityHeadersMiddleware` adds CSP, `X-Frame-Options`, `Permissions-Policy`… to **every** response. `USE_X_FRAME_OPTIONS_DENY` and `Cross-Origin-Opener-Policy` override its defaults (`SAMEORIGIN`, `same-origin-allow-popups`). A new external origin (CDN, map tiles, IdP) must be added to the CSP there; the origin of `Supabase:Url` is added to `connect-src` on its own with `AUTH_PROVIDER=Supabase`. |
| `Forwarded_headers`, `KNOW_NETWORKS` | Required with `USE_HSTS` behind a TLS-terminating proxy: without the forwarded scheme the API sees plain HTTP, sends no HSTS header and redirects in a loop. |
| `LOG_SQL`, `MiniProfiler.Enable` | Diagnostics. |
| `Stripe.*` | Stripe integration; webhooks arrive at `/Checkout/Webhook` via the Stripe CLI. |

## Supabase Auth

With `USE_AUTHENTICATION=true` and `AUTH_PROVIDER=Supabase`, the API validates Supabase access tokens
(`Extensions/SupabaseAuthenticationExtension.cs`): issuer `<Supabase:Url>/auth/v1`, audience
`authenticated`, public keys from `<Supabase:Url>/auth/v1/.well-known/jwks.json`. There is no secret to
configure, only the publishable key. The `AzureAD:*` and `OIDC_*` keys are not needed to authenticate; Microsoft Graph email
still reads `AzureAD:*`.

The Supabase project must be set up accordingly:

- **Asymmetric signing keys** (ES256 or RS256). The JWKS is empty on a project still using the legacy
  HS256 secret, and every token is then rejected.
- **"Confirm email" enabled.** The email is the identity: it gives access to the `Customer` that
  carries it. The token has no trustworthy claim saying the email was confirmed
  (`user_metadata.email_verified` is user-editable). With the setting off, anyone could sign up with
  someone else's email and reach their érablières. Before linking an existing `Customer` for the first
  time, or creating a new one, the API therefore reads `mailer_autoconfirm` from `<Supabase:Url>/auth/v1/settings`: it answers
  403 if emails are auto-confirmed, 503 if the setting cannot be read. This only sees the *current*
  setting: accounts created while it was off stay confirmed. Turn it on first, then delete those accounts,
  and only then switch the API to `AUTH_PROVIDER=Supabase`.
- **Roles in `app_metadata.roles`**, an array such as `["administrateur", "ErabliereAIUser"]`, written
  with the service role. `user_metadata` is never read for roles.

A token without an email, or from an anonymous user, gets a 401. An existing `Customer` is found by
email, whatever the case; its `UniqueName` becomes the lowercase email and `,Supabase` is appended to
its `AccountType`. The `TenantIdPrincipal` policy keeps its name but requires the expected issuer.

For the Angular app (sign-in by magic link, see `ErabliereIU/CLAUDE.md`), the project also needs:

- **Redirect URL** `https://<app>/signin-callback` in *Authentication > URL Configuration*. Otherwise
  Supabase falls back to the Site URL and the sign-in never completes.
- **Email templates** *Magic link* and *Confirm sign up* (the latter is sent on the first sign-in) linking to
  `{{ .RedirectTo }}?token_hash={{ .TokenHash }}&type=email`. The default `{{ .ConfirmationURL }}` works too, but only
  in the browser that asked for the link (PKCE).
- **Google**, optional: enable the provider, then set `supabaseGoogleEnable` in the app's configuration.

## Secrets

Local secrets go through `dotnet user-secrets`, **never** appsettings.

## EF Core migrations

Run from `ErabliereApi/`. Requires `dotnet-ef`, plus `SQL_CONNEXION_STRING` and `USE_SQL` as
**machine environment variables** — the ef tool does not read `launchSettings.json`.

```powershell
dotnet ef --startup-project . migrations add <Name> `
  --output-dir "Depot\Sql\Migrations" --namespace "Depot.Sql.Migrations"
```

## Running the stack

| Command | What it starts |
|---|---|
| `dotnet watch run` in `ErabliereApi/` | API alone. Development: HTTP 5000 / HTTPS 5001. |
| `.\start-light.ps1` | API + Angular dev server (https://localhost:4200). `-startStripe $true` also forwards Stripe webhooks. |
| `.\start-local-debug-services.ps1` | The above plus Stripe CLI login/listen and optional sibling repos (EmailImagesObserver, ErabliereWS, JeuxDonneesErabliereAPI). |
| `docker compose up -d` | Local deployment. `docker build -t erabliereapi:local .` at the repo root. |

## MCP server configuration

`ErabliereApi.Mcp` is configured entirely through environment variables (`ERABLIEREAPI_URL`,
`ERABLIEREAPI_APIKEY`, `ERABLIEREAPI_MCP_TRANSPORT`) — with one exception, the plan gate, which lives
in `appsettings.json` because it's a mapping rather than a scalar. Full table in
[`ErabliereApi.Mcp/Readme.md`](../../ErabliereApi.Mcp/Readme.md#configuration).

## ErabliereAI tools

`ErabliereAI:Tools:*` in `appsettings.json` bounds the tool calling loop of the chat — `Enabled`,
`MaxRounds`, `ToolTimeout`, `TokenBudget`, `Temperature`, `ExcludedTools`, `ApiBaseUrl`,
`ActivityRetention`. `Temperature` overrides `LLMDefaultTemperature` for the completions of a tool
driven exchange only: the platform default of 1 suits a conversation and makes a tool loop invent
search terms and date ranges. Which
plans may use the tools is **not** configured there: the chat reads the same `Mcp:PlanGating` section
as the MCP server, so one deployment decision covers both. Table in
[`README.md`](../../README.md#configuration), rationale in
[`Diagrams/ErabliereAI-Outils-MCP.md`](../../Diagrams/ErabliereAI-Outils-MCP.md).

`ApiBaseUrl` is the one to reach for when the tools stop working behind a proxy: left empty, they
call back the address of the request being served, which a TLS-terminating ingress can make
unreachable from inside the cluster.

`PrimaryAIService` picks the provider — `Google` for Gemini (`GoogleGenAIKey`, `GoogleGenAIModel`),
`Anthropic` for Claude (`AnthropicApiKey`, `AnthropicModel`, `AnthropicMaxTokens` — required by
Anthropic's api, default 16000), anything else for Azure OpenAI. All three run the tool loop;
`GoogleGenAIEnableToolCalling=false` / `AnthropicEnableToolCalling=false` takes the tools away from
that provider alone, leaving the chat answering from the model's own knowledge. Temperature settings
do not apply to the Anthropic provider — current Claude models reject the parameter, so the mapper
never forwards it.

## Auth templates

`config/oauth-oidc.template.json`, `config/oauth-oidc.template.aad.json` and
`config/oauth-oidc.template.supabase.json`. The Angular app fetches
its own copy at **runtime** from `/assets/config/oauth-oidc.json` — changing the target API or auth
mode there needs no rebuild. See `ErabliereIU/CLAUDE.md`.

The API's Entra ID app registration must issue **v2** access tokens (`api.requestedAccessTokenVersion: 2`
in its manifest), or the caller's email is not found in the token — see
[`Infrastructure/Readme.md`](../../Infrastructure/Readme.md).
