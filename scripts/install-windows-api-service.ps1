param(
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path,
    [string]$ServiceName = "AnkiCreateCardLLMApi",
    [string]$DisplayName = "AnkiCreateCardLLM API",
    [string]$ApiUrl = "http://localhost:5000",
    [string]$PublishPath = (Join-Path (Resolve-Path (Join-Path $PSScriptRoot "..")).Path ".publish\api-windows")
)

$ErrorActionPreference = "Stop"

Set-Location -LiteralPath $ProjectRoot

if (-not (Test-Path -LiteralPath (Join-Path $PublishPath "AnkiCreateCardLLM.Api.exe"))) {
    & (Join-Path $PSScriptRoot "publish-windows-api.ps1") -ProjectRoot $ProjectRoot -OutputPath $PublishPath
}

$exePath = Join-Path $PublishPath "AnkiCreateCardLLM.Api.exe"
$binaryPath = "`"$exePath`" --urls $ApiUrl"

$existing = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($existing) {
    Stop-Service -Name $ServiceName -ErrorAction SilentlyContinue
    sc.exe delete $ServiceName | Out-Null
    Start-Sleep -Seconds 2
}

New-Service `
    -Name $ServiceName `
    -BinaryPathName $binaryPath `
    -DisplayName $DisplayName `
    -Description "Runs AnkiCreateCardLLM API as a Windows Service." `
    -StartupType Automatic | Out-Null

Write-Host "Servico criado: $ServiceName"
Write-Host "Configure variaveis de ambiente em nivel Machine antes de iniciar:"
Write-Host "[Environment]::SetEnvironmentVariable('ANKI_AUTOMATION_API_KEY', 'sua-chave', 'Machine')"
Write-Host "[Environment]::SetEnvironmentVariable('ANKI_CONNECT_URL', 'http://127.0.0.1:8765', 'Machine')"
Write-Host ""
Write-Host "Observacao: Windows Service roda na session 0 e pode nao conseguir abrir o Anki Desktop interativo."
Write-Host "Para automacao com abertura do Anki, prefira install-windows-api-task.ps1."
