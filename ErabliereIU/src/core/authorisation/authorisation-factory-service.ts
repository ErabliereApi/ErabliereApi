import { inject, Injectable, Injector, NgZone } from "@angular/core";
import { Router } from "@angular/router";
import { MsalService } from "@azure/msal-angular";
import { EnvironmentService } from "src/environments/environment.service";
import { AuthorisationBypassService } from "./authorisation-bypass-service";
import { AzureADAuthorisationService } from "./azuread-autorisation-service";
import { IAuthorisationSerivce } from "./iauthorisation-service";
import { SupabaseAuthorisationService } from "./supabase-authorisation-service";

@Injectable({ providedIn: 'root' })
export class AuthorisationFactoryService {
    // MsalService et Router sont demandés au besoin : injecter MsalService dans le
    // constructeur initialiserait MSAL même quand le fournisseur est Supabase.
    private readonly _injector = inject(Injector);

    constructor(private readonly _environment: EnvironmentService) {
    }

    private _cache?: IAuthorisationSerivce

    getAuthorisationService(): IAuthorisationSerivce {
        if (this._cache == null) {
            if (this._environment.authEnable) {
                if (this._environment.isSupabase) {
                    this._cache = new SupabaseAuthorisationService(
                        this._environment, this._injector.get(Router), this._injector.get(NgZone));
                }
                else if (this._environment.tenantId != undefined && this._environment.tenantId?.length > 1) {
                    this._cache = new AzureADAuthorisationService(this._injector.get(MsalService), this._environment);
                }
                else {
                    throw new Error("TenantId is not set in the environment file");
                }
            }
            else {
                this._cache = new AuthorisationBypassService();
            }
        }
        
        return this._cache;
    }
}