<#
.SYNOPSIS
    Génère le certificat HTTPS local utilisé par `ng serve` (voir angular.json : sslCert / sslKey).

.DESCRIPTION
    Exporte le certificat de développement de .NET (`dotnet dev-certs https`) en format PEM dans
    ce dossier : localhost.crt et localhost.key. Ces fichiers sont propres à chaque poste et sont
    ignorés par git ; une clé privée ne doit jamais être commitée.

    Le même certificat sert donc à l'API (Kestrel) et au serveur de développement Angular.

.EXAMPLE
    .\localconfig\generer-certificat.ps1
#>
$ErrorActionPreference = 'Stop'

$crt = Join-Path $PSScriptRoot 'localhost.crt'
$key = Join-Path $PSScriptRoot 'localhost.key'

Remove-Item $crt, $key -Force -ErrorAction SilentlyContinue

# Crée le certificat de développement s'il n'existe pas et l'ajoute aux racines de confiance
# (une confirmation Windows peut s'afficher la première fois).
dotnet dev-certs https --trust
if ($LASTEXITCODE -ne 0) { throw "dotnet dev-certs https --trust a échoué ($LASTEXITCODE)" }

dotnet dev-certs https --export-path $crt --format Pem --no-password
if ($LASTEXITCODE -ne 0) { throw "L'exportation du certificat a échoué ($LASTEXITCODE)" }

if (-not (Test-Path $crt) -or -not (Test-Path $key)) {
    throw "Les fichiers $crt et $key n'ont pas été générés."
}

Write-Host "Certificat généré : $crt"
Write-Host "Clé privée générée : $key"
