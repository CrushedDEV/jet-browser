# Genera los filtros de anuncios que viajan con una compilación de Jet (en <Out>\filtros):
#   recursos-ubo.json  scriptlets y redirecciones de uBlock Origin (GPL-3.0), en el formato de adblock-rust
#   motor.dat          motor de bloqueo compilado con todas las listas (ver THIRD_PARTY_NOTICES.md)
#   resources.json     recursos de Brave + uBlock Origin
# Requisitos: git y Node.js. Uso: ./tools/build-filters.ps1 -Out dist   (dist = carpeta con Jet.exe ya compilado)
param([Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = 'Stop'
$Out = (Resolve-Path $Out).Path
$exe = Join-Path $Out 'Jet.exe'
if (-not (Test-Path $exe)) { throw "No encuentro ${exe}: compila Jet antes (dotnet publish src/Pluma -c Release -o $Out)." }
$filtros = Join-Path $Out 'filtros'
New-Item -ItemType Directory -Force $filtros | Out-Null

$tmp = Join-Path ([IO.Path]::GetTempPath()) ('jet-filtros-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory $tmp | Out-Null
try {
    Write-Host 'Descargando uBlock Origin y los recursos de Brave…'
    git clone --depth 1 --quiet https://github.com/gorhill/uBlock (Join-Path $tmp 'ubo')
    Invoke-WebRequest 'https://raw.githubusercontent.com/brave/adblock-resources/master/dist/resources.json' -OutFile (Join-Path $tmp 'brave.json')
    npm install --silent --no-save --prefix (Join-Path $tmp 'deps') acorn | Out-Null

    Write-Host 'Ensamblando los recursos de uBlock Origin…'
    $env:ACORN_DIR = Join-Path $tmp 'deps\node_modules\acorn'
    node (Join-Path $PSScriptRoot 'build-resources.mjs') (Join-Path $tmp 'ubo') (Join-Path $tmp 'brave.json') (Join-Path $filtros 'recursos-ubo.json')

    Write-Host 'Compilando el motor con las listas de filtros…'
    Start-Process $exe -ArgumentList "--update-filters", "`"$filtros`"" -Wait
    $log = Get-Content (Join-Path $filtros 'update.log') -Raw
    if ($log -notmatch 'OK') { throw "Falló la compilación de filtros:`n$log" }
    Remove-Item (Join-Path $filtros 'update.log')
    Write-Host "Listo: $filtros"
}
finally { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }
