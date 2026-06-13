param(
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path,
    [switch]$StopAnki
)

$ErrorActionPreference = "Stop"

function Write-Step {
    param([string]$Message)
    Write-Host "[anki-automation] $Message"
}

Set-Location -LiteralPath $ProjectRoot

Write-Step "Parando docker compose."
docker compose down

$ngrokProcesses = Get-Process -Name "ngrok" -ErrorAction SilentlyContinue
if ($ngrokProcesses) {
    Write-Step "Encerrando ngrok."
    $ngrokProcesses | Stop-Process -Force
}
else {
    Write-Step "ngrok nao estava em execucao."
}

if ($StopAnki) {
    $ankiProcesses = Get-Process | Where-Object { $_.ProcessName -like "anki*" }
    if ($ankiProcesses) {
        Write-Step "Encerrando Anki porque -StopAnki foi informado."
        $ankiProcesses | Stop-Process
    }
}
else {
    Write-Step "Anki Desktop nao foi fechado."
}

Write-Step "Automacao parada."
