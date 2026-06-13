param(
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path,
    [string]$TaskName = "AnkiCreateCardLLMAutomation",
    [ValidateSet("", "Docker", "WindowsProcess")]
    [string]$ApiHostMode = "",
    [int]$DelaySeconds = 30,
    [switch]$RunNow
)

$ErrorActionPreference = "Stop"

function Write-Step {
    param([string]$Message)
    Write-Host "[anki-startup-task] $Message"
}

$scriptPath = Join-Path $ProjectRoot "scripts\start-anki-automation.ps1"
if (-not (Test-Path -LiteralPath $scriptPath)) {
    throw "Script nao encontrado: $scriptPath"
}

$dotenvPath = Join-Path $ProjectRoot ".env"
if (-not (Test-Path -LiteralPath $dotenvPath)) {
    Write-Step "Aviso: .env nao encontrado em $dotenvPath. A task ainda sera criada, mas a automacao precisa das variaveis no ambiente."
}

$powershell = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"
$arguments = @(
    "-NoProfile",
    "-ExecutionPolicy Bypass",
    "-WindowStyle Hidden",
    "-File `"$scriptPath`"",
    "-ProjectRoot `"$ProjectRoot`""
)

if ($ApiHostMode) {
    $arguments += "-ApiHostMode $ApiHostMode"
}

$userId = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
$action = New-ScheduledTaskAction -Execute $powershell -Argument ($arguments -join " ") -WorkingDirectory $ProjectRoot
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $userId
if ($DelaySeconds -gt 0) {
    $trigger.Delay = "PT$($DelaySeconds)S"
}
$principal = New-ScheduledTaskPrincipal -UserId $userId -LogonType Interactive -RunLevel Limited
$settings = New-ScheduledTaskSettingsSet `
    -AllowStartIfOnBatteries `
    -DontStopIfGoingOnBatteries `
    -ExecutionTimeLimit (New-TimeSpan -Hours 0) `
    -RestartCount 3 `
    -RestartInterval (New-TimeSpan -Minutes 1) `
    -MultipleInstances IgnoreNew

Register-ScheduledTask `
    -TaskName $TaskName `
    -Action $action `
    -Trigger $trigger `
    -Principal $principal `
    -Settings $settings `
    -Description "Starts AnkiCreateCardLLM API/ngrok automation at Windows logon. With OFFLINE_QUEUE_ENABLED=true, Anki can stay closed and cards are queued." `
    -Force | Out-Null

Write-Step "Tarefa criada/atualizada: $TaskName"
Write-Step "Usuario: $userId"
Write-Step "Delay no login: $DelaySeconds segundo(s)"
Write-Step "Script executado no login: $scriptPath"
if ($ApiHostMode) {
    Write-Step "Modo da API fixado na task: $ApiHostMode"
}
else {
    Write-Step "Modo da API sera lido do .env ou padrao do start script."
}

if ($RunNow) {
    Write-Step "Iniciando task agora."
    Start-ScheduledTask -TaskName $TaskName
}

Write-Host ""
Write-Host "Comandos uteis:"
Write-Host "  Start-ScheduledTask -TaskName `"$TaskName`""
Write-Host "  Get-ScheduledTaskInfo -TaskName `"$TaskName`""
Write-Host "  .\scripts\uninstall-windows-startup-task.ps1 -TaskName `"$TaskName`""
