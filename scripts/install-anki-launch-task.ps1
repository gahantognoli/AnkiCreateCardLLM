param(
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path,
    [string]$TaskName = "AnkiCreateCardLLMOpenAnki",
    [string]$AnkiExecutablePath = $env:ANKI_EXECUTABLE_PATH
)

$ErrorActionPreference = "Stop"

$scriptPath = Join-Path $ProjectRoot "scripts\open-anki.ps1"
if (-not (Test-Path -LiteralPath $scriptPath)) {
    throw "Script nao encontrado: $scriptPath"
}

$powershell = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"
$arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$scriptPath`""
if ($AnkiExecutablePath) {
    $arguments += " -AnkiExecutablePath `"$AnkiExecutablePath`""
}

$userId = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
$action = New-ScheduledTaskAction -Execute $powershell -Argument $arguments -WorkingDirectory $ProjectRoot
$principal = New-ScheduledTaskPrincipal -UserId $userId -LogonType Interactive -RunLevel Limited
$settings = New-ScheduledTaskSettingsSet `
    -AllowStartIfOnBatteries `
    -DontStopIfGoingOnBatteries `
    -ExecutionTimeLimit (New-TimeSpan -Minutes 5) `
    -MultipleInstances IgnoreNew

Register-ScheduledTask `
    -TaskName $TaskName `
    -Action $action `
    -Principal $principal `
    -Settings $settings `
    -Description "Opens Anki Desktop in the interactive user session for AnkiCreateCardLLM." `
    -Force | Out-Null

Write-Host "Tarefa criada/atualizada: $TaskName"
Write-Host "Usuario interativo: $userId"
Write-Host "Teste com:"
Write-Host "schtasks /Run /TN `"$TaskName`""
