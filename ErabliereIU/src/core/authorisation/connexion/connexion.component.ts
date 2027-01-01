import { ChangeDetectionStrategy, Component, OnDestroy, OnInit } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { EnvironmentService } from 'src/environments/environment.service';
import { AuthorisationFactoryService } from '../authorisation-factory-service';
import { ErreurConnexion, SupabaseAuthorisationService } from '../supabase-authorisation-service';

/**
 * Écran de connexion du mode Supabase. Azure AD a le sien, hébergé par Microsoft.
 */
@Component({
    selector: 'app-connexion',
    templateUrl: './connexion.component.html',
    changeDetection: ChangeDetectionStrategy.Eager,
    imports: [FormsModule, RouterLink]
})
export class ConnexionComponent implements OnInit, OnDestroy {
    private readonly _authService?: SupabaseAuthorisationService;
    private _abonnement?: Subscription;

    courriel: string = '';
    lienEnvoye: boolean = false;
    enCours: boolean = false;
    erreur: string = '';
    readonly googleActif: boolean;

    constructor(
        authFactoryService: AuthorisationFactoryService,
        environmentService: EnvironmentService,
        private readonly _router: Router) {
        const authService = authFactoryService.getAuthorisationService();
        if (authService instanceof SupabaseAuthorisationService) {
            this._authService = authService;
        }
        this.googleActif = environmentService.supabaseGoogleEnable ?? false;
    }

    async ngOnInit(): Promise<void> {
        // Le lien magique s'ouvre souvent dans un autre onglet : celui-ci suit la connexion.
        this._abonnement = this._authService?.loginChanged.subscribe(connecte => {
            if (connecte) {
                this._router.navigate(['/'], { replaceUrl: true });
            }
        });

        if (this._authService == null || await this._authService.isLoggedIn()) {
            this._router.navigate(['/'], { replaceUrl: true });
        }
    }

    ngOnDestroy(): void {
        this._abonnement?.unsubscribe();
    }

    envoyerLien(): Promise<void> {
        return this.executer(async authService => {
            this.courriel = this.courriel.trim();
            await authService.envoyerLienMagique(this.courriel);
            this.lienEnvoye = true;
        });
    }

    connexionGoogle(): Promise<void> {
        return this.executer(authService => authService.connexionGoogle());
    }

    recommencer(): void {
        this.lienEnvoye = false;
        this.erreur = '';
    }

    private async executer(action: (authService: SupabaseAuthorisationService) => Promise<void>): Promise<void> {
        if (this._authService == null || this.enCours) {
            return;
        }

        this.enCours = true;
        this.erreur = '';

        try {
            await action(this._authService);
        }
        catch (error) {
            console.error(error);
            this.erreur = error instanceof ErreurConnexion ? error.message : "La connexion a échoué. Réessayez plus tard.";
        }
        finally {
            this.enCours = false;
        }
    }
}
