param(
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path,
    [string]$ApiUrl = "http://localhost:5000",
    [int]$HealthTimeoutSeconds = 90,
    [ValidateSet("", "Docker", "WindowsProcess")]
    [string]$ApiHostMode = ""
)

$ErrorActionPreference = "Stop"

function Write-Step {
    param([string]$Message)
    Write-Host "[anki-automation] $Message"
}

function Show-Diagnostics {
    param([string]$Reason)

    Write-Host ""
    Write-Host "[anki-automation] Falha: $Reason" -ForegroundColor Red
    Write-Host ""
    Write-Host "[anki-automation] Ultimos logs do container api:"
    try {
        docker compose logs --tail 120 api
    }
    catch {
        Write-Host "[anki-automation] Nao foi possivel obter logs do Docker: $($_.Exception.Message)"
    }

    $logDir = Join-Path $ProjectRoot "logs"
    $ngrokOutLog = Join-Path $logDir "ngrok.out.log"
    $ngrokErrLog = Join-Path $logDir "ngrok.err.log"

    if (Test-Path -LiteralPath $ngrokOutLog) {
        Write-Host ""
        Write-Host "[anki-automation] Ultimas linhas do ngrok stdout:"
        Get-Content -LiteralPath $ngrokOutLog -Tail 80
    }
    if (Test-Path -LiteralPath $ngrokErrLog) {
        Write-Host ""
        Write-Host "[anki-automation] Ultimas linhas do ngrok stderr:"
        Get-Content -LiteralPath $ngrokErrLog -Tail 80
    }

    $apiOutLog = Join-Path $logDir "api-windows.out.log"
    $apiErrLog = Join-Path $logDir "api-windows.err.log"
    if (Test-Path -LiteralPath $apiOutLog) {
        Write-Host ""
        Write-Host "[anki-automation] Ultimas linhas da API Windows stdout:"
        Get-Content -LiteralPath $apiOutLog -Tail 80
    }
    if (Test-Path -LiteralPath $apiErrLog) {
        Write-Host ""
        Write-Host "[anki-automation] Ultimas linhas da API Windows stderr:"
        Get-Content -LiteralPath $apiErrLog -Tail 80
    }
}

function Import-DotEnv {
    param([string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) {
        return
    }

    Get-Content -LiteralPath $Path | ForEach-Object {
        $line = $_.Trim()
        if ($line.Length -eq 0 -or $line.StartsWith("#") -or -not $line.Contains("=")) {
            return
        }

        $name, $value = $line.Split("=", 2)
        $name = $name.Trim()
        $value = $value.Trim().Trim('"').Trim("'")
        if ($name.Length -gt 0 -and -not [Environment]::GetEnvironmentVariable($name, "Process")) {
            [Environment]::SetEnvironmentVariable($name, $value, "Process")
        }
    }
}

function Find-AnkiExecutable {
    if ($env:ANKI_EXECUTABLE_PATH -and (Test-Path -LiteralPath $env:ANKI_EXECUTABLE_PATH)) {
        return $env:ANKI_EXECUTABLE_PATH
    }

    $candidates = @(
        "$env:LOCALAPPDATA\Programs\Anki\anki.exe",
        "$env:ProgramFiles\Anki\anki.exe",
        "${env:ProgramFiles(x86)}\Anki\anki.exe"
    )

    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path -LiteralPath $candidate)) {
            return $candidate
        }
    }

    return "anki"
}

function Ensure-AnkiRunning {
    $ankiProcess = Get-Process | Where-Object { $_.ProcessName -like "anki*" } | Select-Object -First 1
    if ($ankiProcess) {
        Write-Step "Anki ja esta em execucao. PID: $($ankiProcess.Id)"
        return
    }

    Ensure-AnkiLaunchTask

    $ankiExe = Find-AnkiExecutable
    Write-Step "Abrindo Anki Desktop usando: $ankiExe"
    Start-Process -FilePath $ankiExe -WindowStyle Normal
}

function Ensure-AnkiLaunchTask {
    if ($ApiHostMode -ne "WindowsProcess") {
        return
    }

    $taskName = if ($env:ANKI_LAUNCH_TASK_NAME) { $env:ANKI_LAUNCH_TASK_NAME } else { "AnkiCreateCardLLMOpenAnki" }
    $task = Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
    if ($task) {
        return
    }

    Write-Step "Criando tarefa interativa para abrir o Anki: $taskName"
    $args = @{
        ProjectRoot = $ProjectRoot
        TaskName = $taskName
    }
    if ($env:ANKI_EXECUTABLE_PATH) {
        $args.AnkiExecutablePath = $env:ANKI_EXECUTABLE_PATH
    }
    & (Join-Path $PSScriptRoot "install-anki-launch-task.ps1") @args
}

function Wait-For-AnkiConnect {
    $deadline = (Get-Date).AddSeconds(60)
    while ((Get-Date) -lt $deadline) {
        try {
            $body = @{ action = "version"; version = 6; params = @{} } | ConvertTo-Json -Compress
            $response = Invoke-RestMethod -Method Post -Uri "http://127.0.0.1:8765" -Body $body -ContentType "application/json" -TimeoutSec 5
            if ($null -ne $response.result) {
                Write-Step "AnkiConnect online. Versao: $($response.result)"
                return
            }
        }
        catch {
            Start-Sleep -Seconds 2
        }
    }

    throw "AnkiConnect nao respondeu em http://127.0.0.1:8765. Confira se o add-on esta instalado e habilitado."
}

function Test-OfflineQueueEnabled {
    if (-not $env:OFFLINE_QUEUE_ENABLED) {
        return $true
    }

    return $env:OFFLINE_QUEUE_ENABLED -notmatch '^(false|0|no)$'
}

function Start-Api {
    if ($ApiHostMode -eq "WindowsProcess") {
        Stop-DockerApiIfRunning
        Start-WindowsApiProcess
        return
    }

    Write-Step "Subindo API com docker compose na porta 5000."
    docker compose up -d --build api
}

function Stop-DockerApiIfRunning {
    try {
        $containerId = docker compose ps -q api 2>$null
        if ($containerId) {
            Write-Step "Parando container api para liberar a porta 5000 antes do modo WindowsProcess."
            docker compose stop api | Out-Null
        }
    }
    catch {
        Write-Step "Nao foi possivel verificar/parar container api: $($_.Exception.Message)"
    }
}

function Start-WindowsApiProcess {
    $existing = Get-Process -Name "AnkiCreateCardLLM.Api" -ErrorAction SilentlyContinue
    if ($existing) {
        Write-Step "Parando API Windows existente para garantir codigo/config atual. PID(s): $($existing.Id -join ', ')"
        $existing | Stop-Process -Force
        Start-Sleep -Seconds 2
    }

    $publishPath = Join-Path $ProjectRoot ".publish\api-windows"
    $exePath = Join-Path $publishPath "AnkiCreateCardLLM.Api.exe"
    Write-Step "Publicando API Windows para garantir codigo mais recente."
    & (Join-Path $PSScriptRoot "publish-windows-api.ps1") -ProjectRoot $ProjectRoot -OutputPath $publishPath

    $logDir = Join-Path $ProjectRoot "logs"
    New-Item -ItemType Directory -Force -Path $logDir | Out-Null
    $apiOutLog = Join-Path $logDir "api-windows.out.log"
    $apiErrLog = Join-Path $logDir "api-windows.err.log"

    $env:ASPNETCORE_URLS = $ApiUrl
    Write-Step "Iniciando API como processo Windows: $exePath"
    Start-Process `
        -FilePath $exePath `
        -ArgumentList @("--urls", $ApiUrl) `
        -WorkingDirectory $publishPath `
        -WindowStyle Hidden `
        -RedirectStandardOutput $apiOutLog `
        -RedirectStandardError $apiErrLog
}

function Ensure-NgrokRunning {
    $expectedPublicUrl = if ($env:NGROK_DOMAIN) { "https://$env:NGROK_DOMAIN" } else { $null }
    $existing = Get-Process -Name "ngrok" -ErrorAction SilentlyContinue
    if ($existing) {
        $tunnel = Get-NgrokTunnel
        if ($tunnel) {
            if (-not $expectedPublicUrl -or $tunnel.public_url -eq $expectedPublicUrl) {
                $script:PublicApiUrl = $tunnel.public_url.TrimEnd("/")
                Write-Step "ngrok ja esta em execucao. URL publica: $script:PublicApiUrl. PID: $($existing[0].Id)"
                return
            }
        }

        $currentUrl = if ($tunnel) { $tunnel.public_url } else { "desconhecido" }
        Write-Step "ngrok ja estava em execucao, mas nao usa o dominio esperado. Atual: $currentUrl. Esperado: $expectedPublicUrl"
        Write-Step "Encerrando ngrok existente para reiniciar com o dominio correto."
        $existing | Stop-Process -Force
        Start-Sleep -Seconds 2
    }

    $logDir = Join-Path $ProjectRoot "logs"
    New-Item -ItemType Directory -Force -Path $logDir | Out-Null
    $ngrokOutLog = Join-Path $logDir "ngrok.out.log"
    $ngrokErrLog = Join-Path $logDir "ngrok.err.log"

    $arguments = @("http", $ApiUrl, "--log=stdout")
    if ($env:NGROK_DOMAIN) {
        $arguments = @("http", "--domain=$env:NGROK_DOMAIN", $ApiUrl, "--log=stdout")
        Write-Step "Iniciando ngrok com dominio fixo https://$env:NGROK_DOMAIN -> $ApiUrl"
    }
    else {
        Write-Step "NGROK_DOMAIN nao configurado. Iniciando ngrok free com URL aleatoria -> $ApiUrl"
    }

    Start-Process `
        -FilePath "ngrok" `
        -ArgumentList $arguments `
        -WorkingDirectory $ProjectRoot `
        -WindowStyle Hidden `
        -RedirectStandardOutput $ngrokOutLog `
        -RedirectStandardError $ngrokErrLog

    try {
        $script:PublicApiUrl = Wait-For-NgrokPublicUrl -ExpectedPublicUrl $expectedPublicUrl
    }
    catch {
        if ($env:NGROK_DOMAIN -and (Test-NgrokCustomDomainPlanError -ErrorLogPath $ngrokErrLog)) {
            Write-Step "O plano atual do ngrok nao permite dominio fixo. Fazendo fallback para URL aleatoria do plano free."
            Get-Process -Name "ngrok" -ErrorAction SilentlyContinue | Stop-Process -Force
            Start-Sleep -Seconds 2

            Clear-Content -LiteralPath $ngrokOutLog -ErrorAction SilentlyContinue
            Clear-Content -LiteralPath $ngrokErrLog -ErrorAction SilentlyContinue

            Start-Process `
                -FilePath "ngrok" `
                -ArgumentList @("http", $ApiUrl, "--log=stdout") `
                -WorkingDirectory $ProjectRoot `
                -WindowStyle Hidden `
                -RedirectStandardOutput $ngrokOutLog `
                -RedirectStandardError $ngrokErrLog

            $script:PublicApiUrl = Wait-For-NgrokPublicUrl -ExpectedPublicUrl $null
        }
        else {
            throw
        }
    }

    Write-Step "ngrok online. URL publica: $script:PublicApiUrl"
}

function Test-NgrokCustomDomainPlanError {
    param([string]$ErrorLogPath)

    if (-not (Test-Path -LiteralPath $ErrorLogPath)) {
        return $false
    }

    $log = Get-Content -LiteralPath $ErrorLogPath -Raw
    return $log.Contains("ERR_NGROK_313") -or
        $log.Contains("Only paid plans may create endpoints with custom subdomains")
}

function Get-NgrokTunnel {
    try {
        $response = Invoke-RestMethod -Method Get -Uri "http://127.0.0.1:4040/api/tunnels" -TimeoutSec 3
        return $response.tunnels |
            Where-Object { $_.proto -eq "https" -or $_.public_url -like "https://*" } |
            Select-Object -First 1
    }
    catch {
        return $null
    }
}

function Wait-For-NgrokPublicUrl {
    param([string]$ExpectedPublicUrl)

    $deadline = (Get-Date).AddSeconds(45)
    while ((Get-Date) -lt $deadline) {
        $tunnel = Get-NgrokTunnel
        if ($tunnel -and $tunnel.public_url) {
            $publicUrl = $tunnel.public_url.TrimEnd("/")
            if (-not $ExpectedPublicUrl -or $publicUrl -eq $ExpectedPublicUrl) {
                return $publicUrl
            }
        }
        Start-Sleep -Seconds 2
    }

    if ($ExpectedPublicUrl) {
        throw "ngrok nao publicou o dominio esperado: $ExpectedPublicUrl."
    }

    throw "ngrok nao publicou uma URL publica pela API local em http://127.0.0.1:4040/api/tunnels."
}

function Wait-For-ApiHealth {
    if (-not $env:ANKI_AUTOMATION_API_KEY) {
        throw "ANKI_AUTOMATION_API_KEY nao configurada. Defina no ambiente ou no arquivo .env."
    }

    $deadline = (Get-Date).AddSeconds($HealthTimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        try {
            Invoke-RestMethod -Method Get -Uri "$ApiUrl/health" -TimeoutSec 5 | Out-Null
            if (Test-OfflineQueueEnabled) {
                try {
                    Invoke-RestMethod -Method Get -Uri "$ApiUrl/anki/health" -Headers @{ "X-Api-Key" = $env:ANKI_AUTOMATION_API_KEY } -TimeoutSec 5 | Out-Null
                    Write-Step "API health OK. AnkiConnect tambem esta online."
                }
                catch {
                    Write-Step "API health OK. AnkiConnect offline; cards serao salvos na fila local ate o Anki abrir."
                }
            }
            else {
                Invoke-RestMethod -Method Get -Uri "$ApiUrl/anki/health" -Headers @{ "X-Api-Key" = $env:ANKI_AUTOMATION_API_KEY } -TimeoutSec 10 | Out-Null
                Write-Step "API e Anki health OK."
            }
            return
        }
        catch {
            Start-Sleep -Seconds 3
        }
    }

    throw "API nao ficou saudavel em $ApiUrl dentro de $HealthTimeoutSeconds segundos."
}

function Wait-For-PublicHealth {
    if (-not $script:PublicApiUrl) {
        $tunnel = Get-NgrokTunnel
        if ($tunnel -and $tunnel.public_url) {
            $script:PublicApiUrl = $tunnel.public_url.TrimEnd("/")
        }
    }

    if (-not $script:PublicApiUrl) {
        throw "URL publica do ngrok nao encontrada."
    }

    $publicUrl = $script:PublicApiUrl
    $deadline = (Get-Date).AddSeconds($HealthTimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        try {
            Invoke-RestMethod -Method Get -Uri "$publicUrl/health" -TimeoutSec 10 | Out-Null
            if (Test-OfflineQueueEnabled) {
                Write-Step "Endpoint publico ngrok health OK. AnkiConnect pode sincronizar depois quando o Anki abrir."
            }
            else {
                Invoke-RestMethod -Method Get -Uri "$publicUrl/anki/health" -Headers @{ "X-Api-Key" = $env:ANKI_AUTOMATION_API_KEY } -TimeoutSec 15 | Out-Null
                Write-Step "Endpoint publico ngrok health OK."
            }
            return
        }
        catch {
            Start-Sleep -Seconds 3
        }
    }

    throw "Endpoint publico nao ficou saudavel em $publicUrl dentro de $HealthTimeoutSeconds segundos."
}

Set-Location -LiteralPath $ProjectRoot
Import-DotEnv -Path (Join-Path $ProjectRoot ".env")

if (-not $ApiHostMode) {
    $ApiHostMode = if ($env:API_HOST_MODE) { $env:API_HOST_MODE } else { "Docker" }
}

if ($ApiHostMode -eq "WindowsProcess") {
    if (-not $env:ANKI_LAUNCH_TASK_NAME) {
        $env:ANKI_LAUNCH_TASK_NAME = "AnkiCreateCardLLMOpenAnki"
    }
    if (-not $env:ANKI_CONNECT_URL -or $env:ANKI_CONNECT_URL -like "*host.docker.internal*") {
        $env:ANKI_CONNECT_URL = "http://127.0.0.1:8765"
    }
}
else {
    if (-not $env:ANKI_CONNECT_URL -or $env:ANKI_CONNECT_URL -like "*127.0.0.1*" -or $env:ANKI_CONNECT_URL -like "*localhost*") {
        $env:ANKI_CONNECT_URL = "http://host.docker.internal:8765"
    }
}
if (-not $env:DECK_NAME) {
    $env:DECK_NAME = "English Vocabulary - Intermediate+"
}
if (-not $env:MODEL_NAME) {
    $env:MODEL_NAME = "English Vocabulary Sentence"
}
if (-not $env:ANKI_STARTUP_TIMEOUT_SECONDS) {
    $env:ANKI_STARTUP_TIMEOUT_SECONDS = "120"
}
if (-not $env:OFFLINE_QUEUE_ENABLED) {
    $env:OFFLINE_QUEUE_ENABLED = "true"
}
if ($env:NGROK_DOMAIN) {
    $script:PublicApiUrl = "https://$env:NGROK_DOMAIN"
}
if ($script:PublicApiUrl -and -not $env:OPENAPI_SERVER_URL) {
    $env:OPENAPI_SERVER_URL = $script:PublicApiUrl
}

try {
    Write-Step "Projeto: $ProjectRoot"
    Write-Step "Modo da API: $ApiHostMode"
    if (Test-OfflineQueueEnabled) {
        Write-Step "Fila offline habilitada. O Anki nao sera aberto no startup; cards criados com Anki fechado ficarao pendentes."
    }
    else {
        Ensure-AnkiRunning
        Wait-For-AnkiConnect
    }

    Start-Api

    Wait-For-ApiHealth
    Ensure-NgrokRunning
    Wait-For-PublicHealth

    Write-Host ""
    Write-Host "Anki automation online."
    Write-Host "API local:        $ApiUrl"
    if ($script:PublicApiUrl) {
        Write-Host "API publica:      $script:PublicApiUrl"
        Write-Host "OpenAPI publico:  $script:PublicApiUrl/swagger/v1/swagger.json"
    }
    Write-Host "Deck:             $env:DECK_NAME"
    Write-Host "Model:            $env:MODEL_NAME"
    if (Test-OfflineQueueEnabled) {
        Write-Host "Fila offline:     habilitada"
        Write-Host "Pendentes local:  GET $ApiUrl/anki/pending"
        Write-Host "Sincronizar:      POST $ApiUrl/anki/sync depois de abrir o Anki"
    }
}
catch {
    Show-Diagnostics -Reason $_.Exception.Message
    throw
}
