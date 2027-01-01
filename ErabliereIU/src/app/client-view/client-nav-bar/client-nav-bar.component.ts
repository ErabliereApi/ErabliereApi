import { ChangeDetectionStrategy, Component, Input, OnInit } from '@angular/core';
import { AuthorisationFactoryService } from 'src/core/authorisation/authorisation-factory-service';
import { IAuthorisationSerivce } from 'src/core/authorisation/iauthorisation-service';
import { EnvironmentService } from 'src/environments/environment.service';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { ErabliereApi } from 'src/core/erabliereapi.service';
import {ConnectionButtonComponent} from "src/core/authorisation/connection-button/connection-button.component";

@Component({
    selector: 'client-nav-bar',
    templateUrl: 'client-nav-bar.component.html',
    imports: [RouterLink, RouterLinkActive, ConnectionButtonComponent],
    changeDetection: ChangeDetectionStrategy.Eager,
})
export class ClientNavBarComponent implements OnInit {
  private readonly _authService: IAuthorisationSerivce

  @Input() idErabliereSelectionee?: string;
  @Input() thereIsAtLeastOneErabliere: boolean;

  useAuthentication: boolean = false;
  isLoggedIn: boolean;
  isAdminUser: boolean = false;
  isErabliereAIUser: boolean = false;
  mapFeatureEnable: boolean = false;

  constructor(
      authFactoryService: AuthorisationFactoryService,
      private readonly _environmentService: EnvironmentService,
      private readonly _api: ErabliereApi) {
    this._authService = authFactoryService.getAuthorisationService()
    this.useAuthentication = this._environmentService.authEnable ?? false;
    this.thereIsAtLeastOneErabliere = false
    this.isLoggedIn = !this.useAuthentication
  }

  ngOnInit(): void {
    this.checkApiFeaturesEnable();
    this.checkRoles().catch(err => console.error(err));
  }

  checkApiFeaturesEnable() {
    // look at the openapi spec to see if the call endpoint is enable
    this._api.getOpenApiSpec().then(spec => {
      this.mapFeatureEnable = spec.paths['/api/Map/access-token/{provider}'] != null
    })
    .catch(err => {
        console.error(err);
    });
  }

  private async checkRoles() {
      // isLoggedIn d'abord : le service Azure AD ne connaît pas l'utilisateur avant cet appel.
      await this._authService.isLoggedIn();
      this.isAdminUser = await this._authService.userIsInRole("administrateur");
      this.isErabliereAIUser = await this._authService.userIsInRole("ErabliereAIUser");
  }

  onLoginChange(loginState: boolean) {
      this.isLoggedIn = loginState;
      this.checkRoles().catch(err => console.error(err));
  }
}
