import { ChangeDetectionStrategy, Component, OnInit } from '@angular/core';
import { AuthorisationFactoryService } from 'src/core/authorisation/authorisation-factory-service';
import { IAuthorisationSerivce } from 'src/core/authorisation/iauthorisation-service';
import { EnvironmentService } from '../../../environments/environment.service';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { ErabliereApi } from 'src/core/erabliereapi.service';
import {ConnectionButtonComponent} from "src/core/authorisation/connection-button/connection-button.component";

@Component({
    selector: 'ai-nav-bar',
    changeDetection: ChangeDetectionStrategy.Eager,
    templateUrl: 'ai-nav-bar.component.html',
    imports: [RouterLink, RouterLinkActive, ConnectionButtonComponent]
})
export class AiNavBarComponent implements OnInit {
  private readonly _authService: IAuthorisationSerivce

  useAuthentication: boolean = false;
  isLoggedIn: boolean;
  isAdminUser: boolean = false;
  mapFeatureEnable: boolean = false;

  constructor(
      authFactoryService: AuthorisationFactoryService,
      private readonly _environmentService: EnvironmentService,
      private readonly _api: ErabliereApi) {
    this._authService = authFactoryService.getAuthorisationService()
    this.useAuthentication = this._environmentService.authEnable ?? false;
    this.isLoggedIn = !this.useAuthentication
  }

  ngOnInit(): void {
    this.checkApiFeaturesEnable();
    this.checkRoleAdmin().catch(err => console.error(err));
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

  private async checkRoleAdmin() {
      // isLoggedIn d'abord : le service Azure AD ne connaît pas l'utilisateur avant cet appel.
      await this._authService.isLoggedIn();
      this.isAdminUser = await this._authService.userIsInRole("administrateur");
  }

  onLoginChange(loginState: boolean) {
      this.isLoggedIn = loginState;
      this.checkRoleAdmin().catch(err => console.error(err));
  }
}
