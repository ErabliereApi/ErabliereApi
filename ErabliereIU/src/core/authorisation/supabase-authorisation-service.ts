import { NgZone } from '@angular/core';
import { Router } from '@angular/router';
import type { AuthError, Session, SupabaseClient } from '@supabase/supabase-js';
import { Subject } from 'rxjs';
import { EnvironmentService } from 'src/environments/environment.service';
import { AppUser } from 'src/model/appuser';
import { AuthResponse } from 'src/model/authresponse';
import { IAuthorisationSerivce } from './iauthorisation-service';

/** Clé du localStorage où la session est conservée. Aussi utilisée par cypress/support/commands.ts. */
export const CLE_SESSION_SUPABASE = 'erabliereiu-supabase-auth';

/** Courriel et moment de la dernière demande de lien faite dans ce navigateur. */
const CLE_DEMANDE_LIEN = 'erabliereiu-supabase-demande-lien';

/** Durée de validité par défaut d'un lien magique. */
const DUREE_DEMANDE_MS = 3_600_000;

/** Types de lien acceptés au retour d'un courriel. */
const TYPES_LIEN = new Set(['email', 'magiclink', 'signup', 'invite']);

/** Erreur dont le message, en français, peut être montré à l'utilisateur. */
export class ErreurConnexion extends Error { }

/**
 * Authentification par Supabase Auth.
 *
 * La bibliothèque est chargée à la demande : elle ne pèse donc rien pour les
 * déploiements qui utilisent Azure AD.
 */
export class SupabaseAuthorisationService implements IAuthorisationSerivce {
  type: string = 'Supabase';

  private readonly _loginChangedSubject = new Subject<boolean>();
  loginChanged = this._loginChangedSubject.asObservable();

  private _client?: Promise<SupabaseClient>;
  private _session: Session | null = null;

  constructor(
    private readonly _environmentService: EnvironmentService,
    private readonly _router: Router,
    private readonly _zone: NgZone) { }

  async init(): Promise<void> {
    await this.getClient();
  }

  /** Mène à l'écran de connexion : c'est lui qui demande le courriel. */
  async login(): Promise<void> {
    await this._router.navigate(['/connexion']);
  }

  async envoyerLienMagique(courriel: string): Promise<void> {
    const client = await this.getClient();
    const { error } = await client.auth.signInWithOtp({
      email: courriel,
      options: { emailRedirectTo: this.urlRetour() }
    });

    if (error) {
      throw this.traduireErreur(error);
    }

    localStorage.setItem(CLE_DEMANDE_LIEN, JSON.stringify({ courriel: courriel.toLowerCase(), date: Date.now() }));
  }

  /**
   * Indique si le retour porte un lien que ce navigateur n'a pas demandé. L'accepter sans question
   * permettrait à quelqu'un d'envoyer son propre lien pour connecter sa victime à un compte qu'il
   * contrôle. `?code=` n'est pas concerné : PKCE exige déjà le navigateur de la demande.
   */
  lienAConfirmer(): boolean {
    return this.lireParametresRetour().has('token_hash') && this.lireCourrielDemande() == null;
  }

  async connexionGoogle(): Promise<void> {
    const client = await this.getClient();
    const { error } = await client.auth.signInWithOAuth({
      provider: 'google',
      options: { redirectTo: this.urlRetour() }
    });

    if (error) {
      throw this.traduireErreur(error);
    }
  }

  async isLoggedIn(): Promise<boolean> {
    return await this.getAccessToken() != null;
  }

  /**
   * Termine la connexion au retour de la redirection (/signin-callback). Deux formes sont acceptées :
   * - `?code=` : Google, ou le modèle de courriel par défaut. L'échange exige le navigateur qui a fait la demande.
   * - `?token_hash=&type=` : le modèle de courriel recommandé, valide dans n'importe quel navigateur.
   */
  async completeLogin(): Promise<AppUser> {
    const client = await this.getClient();
    const params = this.lireParametresRetour();

    if (params.has('error') || params.has('error_code')) {
      // La description vient de l'url : la montrer laisserait n'importe qui écrire dans la page.
      console.error('Retour de connexion en erreur', params.get('error_code') ?? params.get('error'));
      throw new ErreurConnexion(this.messagePourCode(params.get('error_code')));
    }

    const code = params.get('code');
    const tokenHash = params.get('token_hash');
    const type = params.get('type') ?? 'email';

    if (code) {
      const { data, error } = await client.auth.exchangeCodeForSession(code);
      if (error) {
        throw this.traduireErreur(error);
      }
      this.appliquerSession(data.session);
    }
    else if (tokenHash && TYPES_LIEN.has(type)) {
      await this.echangerLien(client, tokenHash, type);
    }

    if (!await this.isLoggedIn()) {
      throw new ErreurConnexion(this.messagePourCode(null));
    }

    localStorage.removeItem(CLE_DEMANDE_LIEN);

    return this.getUserInfo();
  }

  /**
   * Échange le lien sur un client temporaire : la session en cours n'est remplacée qu'une fois
   * établi que le lien appartient au compte demandé dans ce navigateur.
   */
  private async echangerLien(client: SupabaseClient, tokenHash: string, type: string): Promise<void> {
    const courrielDemande = this.lireCourrielDemande();
    const temporaire = await this.nouveauClient({ persistSession: false, autoRefreshToken: false, storageKey: CLE_SESSION_SUPABASE + '-lien' });
    const { data, error } = await temporaire.auth.verifyOtp({ token_hash: tokenHash, type });

    if (error) {
      throw this.traduireErreur(error);
    }
    if (data.session == null) {
      return;
    }
    if (courrielDemande != null && data.session.user.email?.toLowerCase() !== courrielDemande) {
      await temporaire.auth.signOut({ scope: 'local' });
      throw new ErreurConnexion("Ce lien appartient à un autre compte que celui demandé. Demandez un nouveau lien.");
    }

    const { data: definitive, error: erreurSession } = await client.auth.setSession(data.session);
    if (erreurSession) {
      throw this.traduireErreur(erreurSession);
    }
    this.appliquerSession(definitive.session);
  }

  /** Courriel de la demande en cours dans ce navigateur, ou null s'il n'y en a pas de récente. */
  private lireCourrielDemande(): string | null {
    try {
      const demande = JSON.parse(localStorage.getItem(CLE_DEMANDE_LIEN) ?? 'null');
      return demande != null && Date.now() - demande.date < DUREE_DEMANDE_MS ? demande.courriel ?? null : null;
    }
    catch {
      return null;
    }
  }

  logout(): void {
    this.completeLogout()
      .then(() => this._router.navigate(['/']))
      .catch(err => console.error(err));
  }

  async completeLogout(): Promise<AuthResponse> {
    const client = await this.getClient();
    // « local » : par défaut, Supabase déconnecterait aussi les autres appareils de l'utilisateur.
    const { error } = await client.auth.signOut({ scope: 'local' });
    if (error) {
      console.error('Erreur lors de la déconnexion', error.code ?? error.name);
    }
    localStorage.removeItem(CLE_DEMANDE_LIEN);
    this.appliquerSession(null);
    return new AuthResponse();
  }

  async getAccessToken(): Promise<string | null> {
    const client = await this.getClient();
    // getSession rafraîchit le jeton s'il est expiré ou sur le point de l'être.
    const { data, error } = await client.auth.getSession();

    if (error) {
      console.error('Impossible de rafraîchir la session', error.code ?? error.name);
      return null;
    }

    return data.session?.access_token ?? null;
  }

  async userIsInRole(role: string): Promise<boolean> {
    return this.lireRoles(await this.getAccessToken()).includes(role);
  }

  async getUserInfo(): Promise<AppUser> {
    const jeton = await this.getAccessToken();
    const user = this._session?.user;

    if (jeton == null || user == null) {
      throw new Error('User not logged in');
    }

    return {
      id: user.id,
      name: user.user_metadata?.['full_name'] ?? user.user_metadata?.['name'] ?? user.email ?? null,
      email: user.email ?? null,
      roles: this.lireRoles(jeton)
    };
  }

  private getClient(): Promise<SupabaseClient> {
    this._client ??= this.creerClient().catch(error => {
      // Permet un nouvel essai, par exemple si le réseau a manqué pendant le chargement.
      this._client = undefined;
      throw error;
    });

    return this._client;
  }

  private async nouveauClient(options: { persistSession: boolean, autoRefreshToken: boolean, storageKey: string }): Promise<SupabaseClient> {
    const { supabaseUrl, supabaseAnonKey } = this._environmentService;

    if (!supabaseUrl || !supabaseAnonKey) {
      throw new Error("supabaseUrl et supabaseAnonKey sont requis dans /assets/config/oauth-oidc.json quand authProvider est à « supabase »");
    }

    const { createClient } = await import('@supabase/supabase-js');

    return createClient(supabaseUrl, supabaseAnonKey, {
      auth: {
        // Le défaut de supabase-js, « implicit », place les jetons dans l'url.
        flowType: 'pkce',
        // Le retour est traité par completeLogin, qui peut alors expliquer une erreur.
        detectSessionInUrl: false,
        ...options
      }
    });
  }

  private async creerClient(): Promise<SupabaseClient> {
    const client = await this.nouveauClient({ persistSession: true, autoRefreshToken: true, storageKey: CLE_SESSION_SUPABASE });

    const { data } = await client.auth.getSession();
    this._session = data.session;

    // Couvre aussi une connexion, une déconnexion ou une session révoquée dans un autre onglet.
    client.auth.onAuthStateChange((_evenement, session) => this.appliquerSession(session));

    return client;
  }

  /**
   * N'émet loginChanged que si l'utilisateur change. Supabase répète SIGNED_IN au retour sur
   * l'onglet et TOKEN_REFRESHED à chaque heure : la page serait rechargée pour rien.
   */
  private appliquerSession(session: Session | null): void {
    const change = this._session?.user.id !== session?.user.id;
    this._session = session;

    if (change) {
      this._zone.run(() => this._loginChangedSubject.next(session != null));
    }
  }

  /**
   * Lit app_metadata.roles dans le jeton, comme le fait l'API. user_metadata n'est jamais lu :
   * l'utilisateur peut le modifier. Ces rôles ne servent qu'à l'affichage, l'API décide.
   */
  private lireRoles(jeton: string | null): string[] {
    try {
      const contenu = jeton?.split('.')[1];
      if (!contenu) {
        return [];
      }
      const octets = Uint8Array.from(atob(contenu.replaceAll('-', '+').replaceAll('_', '/')), c => c.codePointAt(0)!);
      const roles = JSON.parse(new TextDecoder().decode(octets))?.app_metadata?.roles;
      return Array.isArray(roles) ? roles.filter(r => typeof r === 'string') : [];
    }
    catch {
      return [];
    }
  }

  /** Supabase renvoie les erreurs dans la requête ou dans le fragment, selon le cas. */
  private lireParametresRetour(): URLSearchParams {
    const params = new URLSearchParams(globalThis.location.search);
    new URLSearchParams(globalThis.location.hash.substring(1)).forEach((valeur, cle) => params.set(cle, valeur));
    return params;
  }

  private urlRetour(): string {
    return globalThis.location.origin + '/signin-callback';
  }

  private traduireErreur(error: AuthError): ErreurConnexion {
    console.error('Erreur de Supabase Auth', error.code ?? error.name);

    if (error.name === 'AuthPKCECodeVerifierMissingError') {
      return new ErreurConnexion("Ouvrez le lien dans le navigateur où vous l'avez demandé, ou demandez un nouveau lien.");
    }
    if (error.name === 'AuthRetryableFetchError') {
      return new ErreurConnexion("Le service de connexion est injoignable. Vérifiez votre connexion Internet et réessayez.");
    }

    return new ErreurConnexion(this.messagePourCode(error.code ?? null));
  }

  private messagePourCode(code: string | null): string {
    switch (code) {
      case 'over_email_send_rate_limit':
      case 'over_request_rate_limit':
        return "Trop de demandes. Attendez une minute avant de réessayer.";
      case 'signup_disabled':
      case 'otp_disabled':
        return "Aucun compte ne peut être créé pour ce courriel. Communiquez avec l'administrateur.";
      case 'email_address_invalid':
      case 'validation_failed':
        return "Ce courriel n'est pas valide.";
      case 'otp_expired':
      case 'flow_state_expired':
      case 'flow_state_not_found':
      case 'bad_code_verifier':
        return "Ce lien est expiré ou a déjà été utilisé. Demandez un nouveau lien.";
      default:
        return "La connexion a échoué. Demandez un nouveau lien.";
    }
  }
}
