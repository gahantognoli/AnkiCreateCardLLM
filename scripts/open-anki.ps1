param(
    [string]$AnkiExecutablePath = $env:ANKI_EXECUTABLE_PATH
)

$ErrorActionPreference = "Stop"

function Find-AnkiExecutable {
    param([string]$ConfiguredPath)

    if ($ConfiguredPath -and (Test-Path -LiteralPath $ConfiguredPath)) {
        return $ConfiguredPath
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

$existing = Get-Process | Where-Object { $_.ProcessName -like "anki*" } | Select-Object -First 1
if ($existing) {
    Write-Host "Anki ja esta aberto. PID: $($existing.Id)"
    exit 0
}

$ankiExe = Find-AnkiExecutable -ConfiguredPath $AnkiExecutablePath
Write-Host "Abrindo Anki: $ankiExe"
Start-Process -FilePath $ankiExe -WindowStyle Normal
