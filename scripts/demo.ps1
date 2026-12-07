<#
.SYNOPSIS
    Levanta ÉGIDA en modo demo y publica solo la web por un túnel de Cloudflare.

.DESCRIPTION
    Con CLOUDFLARE_TUNNEL_TOKEN en .env usa el named tunnel (dominio propio); sin token, un quick tunnel
    con URL aleatoria https://*.trycloudflare.com (solo para pruebas). La API no se publica en el host y la
    web queda además en http://localhost:5173 (solo este equipo) como plan B.
    Guía completa: docs/despliegue-sustentacion.md

.PARAMETER Build
    Reconstruye las imágenes (docker compose up --build).

.PARAMETER Completo
    Levanta también el profile "completo" (zap-completo). Requiere EGIDA_COMPLETO_HABILITADO=true en .env.

.PARAMETER Dominio
    Hostname público del named tunnel (p. ej. egida.midominio.com). Por defecto, EGIDA_DOMINIO de .env.

.PARAMETER Detener
    Cierra el túnel y deja el stack en modo base (docker compose up -d sin el override de demo).

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\scripts\demo.ps1 -Build
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\scripts\demo.ps1 -Detener
#>
[CmdletBinding()]
param(
    [switch]$Build,
    [switch]$Completo,
    [string]$Dominio,
    [switch]$Detener,
    [int]$TiempoMaximoSegundos = 300
)

# Continue (no Stop): en PowerShell 5.1 la salida de error de docker se convertiría en excepción.
$ErrorActionPreference = 'Continue'
$raiz = Split-Path -Parent $PSScriptRoot
Set-Location $raiz

function Salir([string]$mensaje) {
    Write-Host "ERROR: $mensaje" -ForegroundColor Red
    exit 1
}

function Leer-Env([string]$ruta) {
    $valores = @{}
    foreach ($linea in Get-Content -Path $ruta -Encoding UTF8) {
        $l = $linea.Trim()
        if ($l -eq '' -or $l.StartsWith('#') -or -not $l.Contains('=')) { continue }
        $i = $l.IndexOf('=')
        $valores[$l.Substring(0, $i).Trim()] = $l.Substring($i + 1).Trim().Trim('"').Trim("'")
    }
    return $valores
}

function Valor([hashtable]$envArchivo, [string]$clave) {
    # Igual que docker compose: la variable del proceso tiene prioridad sobre .env.
    $delProceso = [Environment]::GetEnvironmentVariable($clave)
    if ($delProceso) { return $delProceso }
    return $envArchivo[$clave]
}

# 1. Docker en marcha y .env presente.
$null = docker info --format '{{.ServerVersion}}' 2>$null
if ($LASTEXITCODE -ne 0) { Salir 'Docker no está en marcha. Abre Docker Desktop y espera a que diga "Engine running".' }
if (-not (Test-Path (Join-Path $raiz '.env'))) { Salir 'No existe .env en la raíz del repo (plantilla: .env.example).' }
$envArchivo = Leer-Env (Join-Path $raiz '.env')

$archivos = @('-f', 'docker-compose.yml', '-f', 'docker-compose.demo.yml')
$todosLosTuneles = @('--profile', 'tunel', '--profile', 'tunel-rapido')

if ($Detener) {
    Write-Host 'Cerrando el túnel y volviendo al modo base...'
    docker compose @archivos @todosLosTuneles rm -s -f cloudflared cloudflared-rapido
    $base = @('up', '-d')
    if ($Completo) { $base = @('--profile', 'completo') + $base }
    docker compose @base
    if ($LASTEXITCODE -ne 0) { Salir 'docker compose up (modo base) falló.' }
    Write-Host 'Listo: sin túnel. Web en http://localhost:5173 y API en http://localhost:5080.' -ForegroundColor Green
    exit 0
}

# 2. Modo del túnel según el token.
$token = Valor $envArchivo 'CLOUDFLARE_TUNNEL_TOKEN'
if ($token) {
    $perfil = 'tunel'; $servicio = 'cloudflared'; $otro = 'cloudflared-rapido'
    Write-Host 'Modo: named tunnel (CLOUDFLARE_TUNNEL_TOKEN definido).'
} else {
    $perfil = 'tunel-rapido'; $servicio = 'cloudflared-rapido'; $otro = 'cloudflared'
    Write-Host 'Modo: quick tunnel (sin CLOUDFLARE_TUNNEL_TOKEN). URL aleatoria, solo para pruebas.' -ForegroundColor Yellow
}

$perfiles = @('--profile', $perfil)
if ($Completo) {
    $perfiles += @('--profile', 'completo')
    if ((Valor $envArchivo 'EGIDA_COMPLETO_HABILITADO') -ne 'true') {
        Write-Host 'AVISO: -Completo levanta zap-completo, pero EGIDA_COMPLETO_HABILITADO no es "true" en .env: la web mostrará el perfil Completo como no disponible.' -ForegroundColor Yellow
    }
}

# Si estaba corriendo el otro modo de túnel, se retira (comparten la red y no deben coexistir).
docker compose @archivos @todosLosTuneles rm -s -f $otro 2>$null | Out-Null

# 3. Levantar.
$up = @('up', '-d')
if ($Build) { $up += '--build' }
docker compose @archivos @perfiles @up
if ($LASTEXITCODE -ne 0) { Salir 'docker compose up falló (revisa el mensaje anterior).' }

# 4. Esperar salud de api (healthcheck) y web (responde en localhost:5173).
$limite = (Get-Date).AddSeconds($TiempoMaximoSegundos)
Write-Host 'Esperando a que api y web respondan...'
$apiOk = $false; $webOk = $false
while ((Get-Date) -lt $limite -and -not ($apiOk -and $webOk)) {
    if (-not $apiOk) {
        $id = (docker compose @archivos ps -q api 2>$null | Select-Object -First 1)
        if ($id) { $apiOk = ((docker inspect -f '{{.State.Health.Status}}' $id 2>$null) -eq 'healthy') }
    }
    if (-not $webOk) {
        try {
            $r = Invoke-WebRequest -Uri 'http://localhost:5173/' -UseBasicParsing -TimeoutSec 5
            $webOk = ($r.StatusCode -eq 200)
        } catch { $webOk = $false }
    }
    if (-not ($apiOk -and $webOk)) { Start-Sleep -Seconds 3 }
}
if (-not $apiOk) { Salir "La API no quedó healthy en $TiempoMaximoSegundos s (docker compose logs api)." }
if (-not $webOk) { Salir "La web no respondió en http://localhost:5173 en $TiempoMaximoSegundos s (docker compose logs web)." }
Write-Host 'api y web listas.' -ForegroundColor Green

# 5. URL pública.
if ($token) {
    if (-not $Dominio) { $Dominio = Valor $envArchivo 'EGIDA_DOMINIO' }
    if ($Dominio) {
        $url = 'https://' + ($Dominio -replace '^https?://', '').TrimEnd('/')
        Write-Host "URL pública: $url" -ForegroundColor Cyan
        $urlPublica = Valor $envArchivo 'EGIDA_URL_PUBLICA'
        if ($urlPublica -ne $url) {
            Write-Host "AVISO: EGIDA_URL_PUBLICA ($urlPublica) no coincide; los enlaces del correo no apuntarán al túnel." -ForegroundColor Yellow
        }
    } else {
        Write-Host 'Túnel conectado. Define EGIDA_DOMINIO en .env (o -Dominio) para mostrar la URL pública.' -ForegroundColor Yellow
    }
} else {
    $url = $null
    while ((Get-Date) -lt $limite -and -not $url) {
        $logs = (docker compose @archivos @perfiles logs --no-color $servicio 2>&1 | Out-String)
        $coincidencias = [regex]::Matches($logs, 'https://[a-z0-9-]+\.trycloudflare\.com')
        if ($coincidencias.Count -gt 0) { $url = $coincidencias[$coincidencias.Count - 1].Value }
        else { Start-Sleep -Seconds 2 }
    }
    if (-not $url) { Salir "No apareció la URL del quick tunnel (docker compose logs $servicio)." }
    Write-Host "URL pública (quick tunnel): $url" -ForegroundColor Cyan
    Write-Host 'La URL cambia cada vez que se reinicia cloudflared-rapido.'
}

Write-Host 'Plan B (solo este equipo): http://localhost:5173'
Write-Host 'Para cerrar el túnel al terminar: powershell -ExecutionPolicy Bypass -File .\scripts\demo.ps1 -Detener'
