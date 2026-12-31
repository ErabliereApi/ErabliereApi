declare namespace Cypress {
    interface Chainable {
        login(): void;
        checkoutEnabled(): Cypress.Chainable<boolean>;
        forceVisit(url: string): void;
    }
}

Cypress.Commands.add('login', () => {
    cy.request({
        method: "GET",
        url: "/assets/config/oauth-oidc.json"
    }).then(body => {
        const config = body.body;

        if (config.authEnable) {
            if (isSupabase(config)) {
                // Le lien magique demande une boîte de courriel : les tests utilisent un compte
                // de test avec mot de passe, créé dans le projet Supabase de test.
                cy.env(["supabaseEmail", "supabasePassword"]).then(env => cy.request({
                    method: "POST",
                    url: `${config.supabaseUrl}/auth/v1/token?grant_type=password`,
                    headers: { apikey: config.supabaseAnonKey },
                    body: {
                        email: env["supabaseEmail"],
                        password: env["supabasePassword"]
                    },
                    // Le corps de la requête contient le mot de passe et la réponse, le jeton.
                    log: false
                })).then(response => {
                    // Même clé que CLE_SESSION_SUPABASE dans supabase-authorisation-service.ts
                    localStorage.setItem("erabliereiu-supabase-auth", JSON.stringify(response.body));
                });
            }
            else if (isAzureAD(config)) {
                cy.request({
                    method: "POST",
                    url: `https://login.microsoftonline.com/${config.tenantId}/oauth2/token`,
                    form: true,
                    body: {
                        grant_type: "client_credentials",
                        client_id: Cypress.env("clientId"),
                        client_secret: Cypress.env("clientSecret"),
                        scope: config.scopes
                    },
                }).then(response => {
                    const ADALToken = response.body.access_token;
                    const expiresOn = response.body.expires_on;

                    localStorage.setItem("adal.token.keys", `${Cypress.env("clientId")}|`);
                    localStorage.setItem(`adal.access.token.key${Cypress.env("clientId")}`, ADALToken);
                    localStorage.setItem(`adal.expiration.key${Cypress.env("clientId")}`, expiresOn);
                    localStorage.setItem("adal.idtoken", ADALToken);
                });
            }
        }
    })
})

Cypress.Commands.add('checkoutEnabled', () => {
    return cy.request({
        method: "GET",
        url: "/assets/config/oauth-oidc.json"
    }).then(body => {
        return body.body;
    }).then(urlInfo => {
        return cy.request({
            method: "GET",
            url: urlInfo.apiUrl + "/api/v1/swagger.json"
        }).then(response => {
            const checkoutEnabled = response.body.paths['/Checkout'] !== undefined;
            return cy.wrap(checkoutEnabled);
        })
    })
})

Cypress.Commands.add('forceVisit', url => {
    cy.window().then(win => {
        return win.open(url, '_self');
    })
})

function isSupabase(config: any) {
    return config.authProvider?.toLowerCase() === "supabase";
}

function isAzureAD(config: any) {
    return config.tenantId != undefined && config.tenantId.length > 1;
}