param(
    [string]$ServiceName = "AnkiCreateCardLLMApi"
)

$ErrorActionPreference = "Stop"

$service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($service) {
    Stop-Service -Name $ServiceName -ErrorAction SilentlyContinue
    sc.exe delete $ServiceName | Out-Null
    Write-Host "Servico removido: $ServiceName"
}
else {
    Write-Host "Servico nao encontrado: $ServiceName"
}
