param(
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path,
    [string]$OutputPath = (Join-Path (Resolve-Path (Join-Path $PSScriptRoot "..")).Path ".publish\api-windows"),
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"

Set-Location -LiteralPath $ProjectRoot
New-Item -ItemType Directory -Force -Path $OutputPath | Out-Null

dotnet publish src\Api\AnkiCreateCardLLM.Api.csproj `
    -c $Configuration `
    -r win-x64 `
    --self-contained false `
    -o $OutputPath

Write-Host "API publicada em: $OutputPath"
Write-Host "Executavel: $(Join-Path $OutputPath 'AnkiCreateCardLLM.Api.exe')"
