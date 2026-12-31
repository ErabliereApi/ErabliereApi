# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Overview

ErabliereIU is the Angular (v22) web front-end for ErabliereAPI, a maple-syrup-production monitoring platform. It is a standalone-component Angular app (no NgModules) that talks to the ErabliereAPI backend over HTTP/OData.

## Commands

- `npm start` — dev server (`ng serve`) over **HTTPS** on `https://localhost:4200` using the cert in `localconfig/` (see below). MSAL redirect auth requires HTTPS, so plain HTTP won't work.
- `npm run build` / `npm run build:prod` — dev / production build to `dist/ErabliereIU`.
- `npm run lint` — ESLint via `ng lint`.
- `npx cypress run` (or `npm run cypress:run`) — run Cypress E2E tests headless. `npm run cypress:open` for interactive.
- Run a single Cypress spec: `npx cypress run --spec "cypress/integration/notes.spec.ts"`.
- `ng extract-i18n --format=json --out-file=src/assets/i18n/ca-fr.json` — regenerate i18n translation files.

There is **no unit-test runner** (no Karma/Jasmine test target). All automated tests are Cypress E2E specs in `cypress/integration/`, which run against a live dev server at `https://localhost:4200`.

### Local HTTPS cert

`ng serve` is configured (`angular.json`) to use `localconfig/localhost.crt` and `localconfig/localhost.key`. These are **not in git** (a private key must never be committed): generate them once per machine with `.\localconfig\generer-certificat.ps1`, which exports the trusted .NET dev certificate (`dotnet dev-certs https`) as PEM. Requires Node 26 for Angular 22 compatibility.

## Runtime configuration (important)

Config is **loaded at runtime**, not baked in at build time. On startup, `provideAppInitializer` calls `EnvironmentService.loadConfig()`, which `fetch`es `/assets/config/oauth-oidc.json` and populates `apiUrl`, `clientId`, `tenantId`, `scopes`, `authEnable`, `authProvider`, etc. See `src/assets/config/oauth-oidc*.json` for example shapes (Azure AD, Supabase, IdentityServer, no-auth, docker). To change the target API or auth in a given environment, edit that JSON — no rebuild needed.

## Architecture

### Authentication is pluggable

Auth is abstracted behind `IAuthorisationSerivce` and resolved at runtime by `AuthorisationFactoryService` (`src/core/authorisation/`):
- `authEnable: false` → `AuthorisationBypassService` (no auth, for local/dev).
- `authEnable: true` + `authProvider: "supabase"` → `SupabaseAuthorisationService` (see below).
- `authEnable: true` + a `tenantId` → `AzureADAuthorisationService` backed by MSAL (`@azure/msal-angular` / Entra ID).

MSAL is wired in `src/app/app.config.ts` (`MSALInstanceFactory`, `MSALInterceptorConfigFactory`) using the runtime `EnvironmentService`. With Supabase, MSAL is never initialised and `MSALInstanceFactory` throws: a component that injects `MsalService` in its constructor breaks that mode. Never call MSAL directly from features — go through `AuthorisationFactoryService.getAuthorisationService()`. Route guards (`src/app/guard/`) do the same: `AdminGuard` checks the `administrateur` role, `AuthenticatedUserGard` checks login.

#### Supabase

| Property | Value |
|---|---|
| `authProvider` | `supabase` |
| `supabaseUrl` | `https://<projet>.supabase.co`, the same as the API's `Supabase:Url` |
| `supabaseAnonKey` | The publishable key (`sb_publishable_…`) or the legacy `anon` key. Safe to expose; never a secret key. |
| `supabaseGoogleEnable` | `true` shows the Google button. The provider must be enabled in Supabase too. |

`login()` navigates to `/connexion` (`connexion/connexion.component`), which sends a magic link. The link, and Google, come back to `/signin-callback`, where `completeLogin()` accepts `?code=` (PKCE) or `?token_hash=&type=`. A `token_hash` link that this browser did not request needs a click to confirm (`lienAConfirmer()`), and one that belongs to another email than the one requested is refused: redeeming it silently would let an attacker sign a victim into the attacker's account. Roles are read from `app_metadata.roles` of the access token, never `user_metadata`, and only drive the display: the API decides. `@supabase/supabase-js` is imported dynamically so Azure AD deployments don't download it: import only **types** from it statically. The settings needed in the Supabase project are in [`.claude/_shared/configuration.md`](../.claude/_shared/configuration.md#supabase-auth).

`cy.login()` signs in with the `supabaseEmail` / `supabasePassword` Cypress env values (`CYPRESS_supabaseEmail`, … or the git-ignored `cypress.env.json`), a test account with a password in a test project.

#### Change detection

Since Angular 22, components whose data loads are triggered by authentication events/subscriptions (MSAL or Supabase, outside Angular's notification zone) must set `ChangeDetectionStrategy.Eager`, otherwise the view silently never updates after data arrives.

### Central data access: `ErabliereApi` service

`src/core/erabliereapi.service.ts` is the single large service wrapping all backend calls. It builds **OData** query strings by hand (`$filter`, `$expand`, `$orderby`) against `EnvironmentService.apiUrl` and attaches auth headers from the resolved auth service. The API uses custom `x-ddr` / `x-dde` HTTP headers to minimize transferred data (delta ranges) — search the repo for these when touching data-fetch optimization. New backend endpoints are added as methods here.

### Feature areas (`src/app/`)

Routing lives in `src/app/app.routes.ts`. Top-level view shells each have their own nav bar and children:
- `client-view/` — main user-facing app (érablières dashboard, capteurs, alertes, notes, rapports, appareils, documentation, profil). The default `''` route redirects to `e` (érablière selection); most routes are keyed by `e/:idErabliereSelectionee/...`.
- `admin-view/` — admin area under `/a`, protected by `AdminGuard` (customers, érablières, API keys, chirpstack, hologram, ipinfos, connected platforms).
- `ai-view/` + `generic/erabliereai/` — ErabliereAI chat/image features (`/ai`, plus public conversation `/ai/public/:conversationId`).
- `map-view/` — érablières map using `mapbox-gl` (`/map`).
- `generic/` — shared components (forms, modal, pagination, customer, directives, erabliereai widgets).
- `model/` — TypeScript interfaces for API DTOs (one file per type).

### UI stack

- Bootstrap 5 (global CSS/JS from `node_modules`, configured in `angular.json`) + `bootstrap-icons`.
- Charts via `ng2-charts` / `chart.js` with the `chartjs-adapter-date-fns` time adapter (registered globally in `app.config.ts`).
- `ngx-mask` for input masking.
- Component selectors use the `app` prefix (kebab-case elements, camelCase attribute directives — flagged as warnings by `eslint.config.js`; many legacy generic components like `ebutton`/`einput`/`emodal` predate the rule). `npm run lint` must stay at 0 errors; warnings are existing debt (`==` in templates, leftover `*ngIf`, selector prefixes) — reduce them when touching a file, don't add new ones. `prefer-inject` and `prefer-on-push-component-change-detection` are intentionally off (constructor injection is the project convention, and MSAL-driven components require `ChangeDetectionStrategy.Eager`).

### i18n

Angular built-in i18n. Source locale is **French** (`fr`); English is provided via `src/assets/i18n/en.json` (see `angular.json` `i18n` block). French is the default language of the app and much of the codebase (identifiers, route paths like `érablieres`, `capteurs`).

## Testing against the real backend

To exercise the `x-ddr`/`x-dde` optimization and CORS-affected headers, build into the API's static root and run ErabliereAPI itself:
`ng build --output-path="..\ErabliereApi\wwwroot\."` then start the ErabliereApi project (same-origin avoids CORS stripping the custom headers).
