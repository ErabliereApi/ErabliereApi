import { ChangeDetectionStrategy, Component, Injector, OnDestroy, OnInit } from '@angular/core';
import { EntraRedirectComponent } from './entra-redirect.component';
import { Router, RouterOutlet } from '@angular/router';
import { ErabliereAIComponent } from 'src/generic/erabliereai/erabliereai-chat.component';
import { ErabliereApi } from 'src/core/erabliereapi.service';
import { MsalBroadcastService, MsalModule, MsalService } from '@azure/msal-angular';
import { IAuthorisationSerivce } from 'src/core/authorisation/iauthorisation-service';
import { AuthorisationFactoryService } from 'src/core/authorisation/authorisation-factory-service';
import { filter, Subject, takeUntil } from 'rxjs';
import { InteractionStatus } from '@azure/msal-browser';

@Component({
  selector: 'app-root',
  templateUrl: 'app.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  imports: [
    RouterOutlet,
    EntraRedirectComponent,
    ErabliereAIComponent,
    MsalModule
  ]
})
export class AppComponent implements OnInit, OnDestroy {
  erabliereAIEnable: boolean = false;
  erabliereAIUserRole: boolean = false;
  authService: IAuthorisationSerivce;
  private readonly _destroying$ = new Subject<void>();
  msalEncryptionInitialize: boolean = false;
  isAIPage: boolean = false;

  constructor(private readonly api: ErabliereApi,
    authServiceFactory: AuthorisationFactoryService,
    private readonly injector: Injector,
    private readonly router: Router) {
    this.authService = authServiceFactory.getAuthorisationService();
    if (this.authService.type != "AuthDisabled") {
      this.authService.loginChanged.subscribe(() => {
        this.checkRoleErabliereAI();
      });
    }
    this.router.events.subscribe((val) => {
      this.isAIPage = this.router.url.startsWith('/ai');
    });
  }

  ngOnInit(): void {
    this.api.getOpenApiSpec().then(spec => {
      this.erabliereAIEnable = spec.paths['/ErabliereAI/Conversations'] !== undefined;
    })
      .catch(err => {
        console.error(err);
      });

    if (this.authService.type == "AzureAD") {
      this.injector.get(MsalBroadcastService).inProgress$
        .pipe(
          filter(
            function (status: InteractionStatus) {
              return status === InteractionStatus.Startup || status === InteractionStatus.None;
            }
          ),
          takeUntil(this._destroying$)
        )
        .subscribe(async (status) => {
          if (this.msalEncryptionInitialize) {
            return;
          }

          await this.authService.init();

          this.msalEncryptionInitialize = true;

          // get the user role to see if it got the ErabliereAIUser role
          // if so, enable the chat widget
          if (this.authService.type == "AzureAD") {
            this.checkRoleErabliereAI();
          }
        });
    }
    else if (this.authService.type == "Supabase") {
      this.authService.init()
        .then(() => this.checkRoleErabliereAI())
        .catch(err => console.error(err))
        // Même en cas d'échec : les pages publiques restent utilisables.
        .finally(() => this.msalEncryptionInitialize = true);
    }
    else {
      this.msalEncryptionInitialize = true;
    }
  }

  private async checkRoleErabliereAI() {
    if (this.authService.type != "AzureAD") {
      this.erabliereAIUserRole = await this.authService.userIsInRole("ErabliereAIUser");
      return;
    }

    const msalService = this.injector.get(MsalService);
    await msalService.instance.initialize();
    const account = msalService.instance.getActiveAccount();
    if (account?.idTokenClaims) {
      const roles = account?.idTokenClaims['roles'];
      if (roles == null) {
        this.erabliereAIUserRole = false;
      }
      else {
        this.erabliereAIUserRole = roles.includes("ErabliereAIUser");
      }
    }
    else {
      this.erabliereAIUserRole = false;
    }
  }

  ngOnDestroy(): void {
    this._destroying$.next(undefined);
    this._destroying$.complete();
  }
}
