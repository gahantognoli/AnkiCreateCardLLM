param(
    [string]$ApiUrl = "http://localhost:5000"
)

$ErrorActionPreference = "Continue"

Write-Host "== Processos =="
Get-Process | Where-Object { $_.ProcessName -like "anki*" -or $_.ProcessName -eq "AnkiCreateCardLLM.Api" -or $_.ProcessName -eq "ngrok" } |
    Select-Object ProcessName, Id, Path |
    Format-Table -AutoSize

Write-Host ""
Write-Host "== Porta 5000 =="
Get-NetTCPConnection -LocalPort 5000 -ErrorAction SilentlyContinue |
    Select-Object LocalAddress, LocalPort, State, OwningProcess |
    Format-Table -AutoSize

Write-Host ""
Write-Host "== AnkiConnect =="
try {
    $body = @{ action = "version"; version = 6; params = @{} } | ConvertTo-Json -Compress
    Invoke-RestMethod -Method Post -Uri "http://127.0.0.1:8765" -Body $body -ContentType "application/json" -TimeoutSec 5 |
        ConvertTo-Json -Depth 5
}
catch {
    Write-Host "Falhou: $($_.Exception.Message)"
}

Write-Host ""
Write-Host "== API /health =="
try {
    Invoke-RestMethod -Method Get -Uri "$ApiUrl/health" -TimeoutSec 5 |
        ConvertTo-Json -Depth 5
}
catch {
    Write-Host "Falhou: $($_.Exception.Message)"
}

Write-Host ""
Write-Host "== API /anki/health =="
if (-not $env:ANKI_AUTOMATION_API_KEY) {
    Write-Host "ANKI_AUTOMATION_API_KEY nao esta definida no processo atual."
}
else {
    try {
        Invoke-RestMethod -Method Get -Uri "$ApiUrl/anki/health" -Headers @{ "X-Api-Key" = $env:ANKI_AUTOMATION_API_KEY } -TimeoutSec 15 |
            ConvertTo-Json -Depth 5
    }
    catch {
        Write-Host "Falhou: $($_.Exception.Message)"
    }
}

Write-Host ""
Write-Host "== Docker api =="
try {
    docker compose ps api
}
catch {
    Write-Host "Falhou: $($_.Exception.Message)"
}
