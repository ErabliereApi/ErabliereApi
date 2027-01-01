import json
import requests
import os
from urllib.parse import urlparse

class ErabliereApiProxy:
  def __init__(self, base_url, auth_provider = None, veryfy_ssl = True):
    self.base_url = base_url
    self.auth_provider = auth_provider
    self.aad_token_provider = None
    self.auth_config = None
    self.verify_ssl = veryfy_ssl
    self.host = urlparse(base_url).netloc
    self.timeout = 5

  path_e = "/erablieres/"

  def get_donnees(self, id_erabliere: str, q: int, o: str):
    data = self.get_request(self.path_e + str(id_erabliere) + "/donnees?q=" + str(q) + "&o=" + o)
    return data.json()

  def envoyer_donnees(self, id_erabliere: str, temperature: int, vaccium: int, niveaubassin: int):
    donnee = {'t': temperature, 'nb': niveaubassin, 'v': vaccium, 'idErabliere': id_erabliere}
    return self.post_request(self.path_e + str(id_erabliere) + "/donnees", donnee)

  def envoyer_dompeux(self, id_erabliere, datedebut, datefin):
    dompeux = {'idErabliere': int(id_erabliere),
               'dd': datedebut,
               'df': datefin}
    return self.post_request(self.path_e + str(id_erabliere) + "/dompeux", dompeux)
  
  def envoyer_donnee_capteur_v2(self, id_capteur, valeur, text = None, date = None):
    donnee = {'V': valeur, 'idCapteur': id_capteur, 'text': text}
    if date is not None:
      donnee['D'] = date
    return self.post_request("/capteurs/" + str(id_capteur) + "/donneesCapteurV2", donnee)

  def creer_capteur(self, id_erabliere, nom, symbole, afficher_capteur_dashboard):
    capteur = {'nom': nom, 'symbole': symbole, 'afficherCapteurDashboard': afficher_capteur_dashboard, 'idErabliere': id_erabliere }
    return self.post_request(self.path_e + str(id_erabliere) + "/capteurs", capteur)

  def get_request(self, action) -> requests.Response:
    h = self.get_headers()
    r = requests.get(self.base_url + action, headers = h, timeout = self.timeout, verify = self.verify_ssl)
    return r

  def post_request(self, action, body) -> requests.Response:
    h = self.get_headers()
    h["Content-Type"] = "Application/json"
    r = requests.post(self.base_url + action, json = body, headers = h, timeout = self.timeout, verify = self.verify_ssl)
    return r

  def get_headers(self):
    token = self.get_token()
    if (self.auth_provider == None or self.auth_provider == "None"):
      return {}
    elif (self.auth_provider == "ApiKey"):
      return {"X-ErabliereApi-ApiKey": str(token)}
    elif (self.auth_provider == "Identity"):
      return {"Authorization": "Bearer " + str(token)}
    elif (self.auth_provider == "AzureAD"):
      return {"Authorization": "Bearer " + str(token)}
    else:
      raise NameError("The name of the auth_provider is invalid. Must be None, 'ApiKey' or 'Identity' or 'AzureAD'. The value was " + str(self.auth_provider) + ".")
    

  def get_token(self):
    if (self.auth_provider == None or self.auth_provider == "None"):
      return None
    if (self.auth_provider == "ApiKey"):
      self.init_auth_config()
      api_key = str(self.auth_config.get("ApiKey") or "").strip()
      if api_key == "":
        raise ValueError("La propriété 'ApiKey' est absente ou vide dans le fichier " + self.get_auth_config_path())
      return api_key
    if (self.auth_provider == "AzureAD"):
      if self.auth_config == None:
        self.init_auth_config();
      if self.aad_token_provider == None:
        # importé au besoin, azure-identity n'est pas requis avec une clé d'api
        from auth.getAccessTokenAAD import AzureADAccessTokenProvider
        self.aad_token_provider = AzureADAccessTokenProvider()
      token = self.aad_token_provider.getAccessToken(self.auth_config)
      return token

    raise NameError("The name of the auth_provider is invalid. Must be None, 'Identity' or 'ApiKey' or 'AzureAD'. The value was " + str(self.auth_provider) + ".")

  def get_auth_config_path(self):
    if (os.name == "nt"):
      return f"E:\\config\\python\\aad-client-credentials.{self.host}.json"
    return f"/home/{os.environ['USER']}/.erabliereapi/auth.{self.host}.config"

  def init_auth_config(self):
    auth_path = self.get_auth_config_path()
    print("Open config from file", auth_path)
    auth_config = open(auth_path,)
    self.auth_config = json.load(auth_config)[0]
    auth_config.close()