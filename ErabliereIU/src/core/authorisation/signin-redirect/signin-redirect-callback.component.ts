import { ChangeDetectionStrategy, Component, OnInit } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { AuthorisationFactoryService } from '../authorisation-factory-service';
import { IAuthorisationSerivce } from '../iauthorisation-service';
import { ErreurConnexion, SupabaseAuthorisationService } from '../supabase-authorisation-service';
import { broadcastResponseToMainFrame } from '@azure/msal-browser/redirect-bridge';

@Component({
    selector: 'app-signin-callback',
    templateUrl: './signin-redirect-callback.component.html',
    changeDetection: ChangeDetectionStrategy.Eager,
    imports: [RouterLink],
    standalone: true
})

export class SigninRedirectCallbackComponent implements OnInit {
    private readonly _authService: IAuthorisationSerivce

    erreur: string = '';
    confirmationRequise: boolean = false;

    constructor(authFactoryService: AuthorisationFactoryService, private readonly _router: Router) {
        this._authService = authFactoryService.getAuthorisationService();
    }

    ngOnInit() {
        if (this._authService.type == "AzureAD") {
            broadcastResponseToMainFrame();
        }
        else if (this._authService instanceof SupabaseAuthorisationService && this._authService.lienAConfirmer()) {
            this.confirmationRequise = true;
        }
        else {
            this.terminerConnexion();
        }
    }

    terminerConnexion() {
        this.confirmationRequise = false;
        this._authService.completeLogin().then(() => {
            // replaceUrl retire aussi le code à usage unique de l'historique.
            this._router.navigate(['/'], { replaceUrl: true });
        }).catch(error => {
            console.error(error);
            this.erreur = error instanceof ErreurConnexion ? error.message : "La connexion a échoué. Demandez un nouveau lien.";
        });
    }
}
