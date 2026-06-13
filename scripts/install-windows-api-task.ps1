param(
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path,
    [string]$TaskName = "AnkiCreateCardLLMApi",
    [string]$ApiUrl = "http://localhost:5000",
    [string]$PublishPath = (Join-Path (Resolve-Path (Join-Path $PSScriptRoot "..")).Path ".publish\api-windows")
)

$ErrorActionPreference = "Stop"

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

Set-Location -LiteralPath $ProjectRoot
Import-DotEnv -Path (Join-Path $ProjectRoot ".env")

if (-not (Test-Path -LiteralPath (Join-Path $PublishPath "AnkiCreateCardLLM.Api.exe"))) {
    & (Join-Path $PSScriptRoot "publish-windows-api.ps1") -ProjectRoot $ProjectRoot -OutputPath $PublishPath
}

if (-not $env:ANKI_AUTOMATION_API_KEY) {
    throw "ANKI_AUTOMATION_API_KEY nao configurada. Defina no ambiente ou no arquivo .env."
}

if (-not $env:ANKI_CONNECT_URL) {
    $env:ANKI_CONNECT_URL = "http://127.0.0.1:8765"
}
if (-not $env:DECK_NAME) {
    $env:DECK_NAME = "English Vocabulary - Intermediate+"
}
if (-not $env:MODEL_NAME) {
    $env:MODEL_NAME = "English Vocabulary Sentence"
}

$exePath = Join-Path $PublishPath "AnkiCreateCardLLM.Api.exe"
$logDir = Join-Path $ProjectRoot "logs"
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$stdoutLog = Join-Path $logDir "api-windows.out.log"
$stderrLog = Join-Path $logDir "api-windows.err.log"

$envBlock = @(
    "`$env:ANKI_AUTOMATION_API_KEY='$($env:ANKI_AUTOMATION_API_KEY.Replace("'", "''"))'",
    "`$env:ANKI_CONNECT_URL='$($env:ANKI_CONNECT_URL.Replace("'", "''"))'",
    "`$env:DECK_NAME='$($env:DECK_NAME.Replace("'", "''"))'",
    "`$env:MODEL_NAME='$($env:MODEL_NAME.Replace("'", "''"))'",
    "`$env:ASPNETCORE_URLS='$ApiUrl'"
)

if ($env:OPENAPI_SERVER_URL) {
    $envBlock += "`$env:OpenApi__ServerUrl='$($env:OPENAPI_SERVER_URL.Replace("'", "''"))'"
}

$command = @"
$($envBlock -join "; ")
Start-Process -FilePath '$($exePath.Replace("'", "''"))' -ArgumentList '--urls', '$ApiUrl' -WorkingDirectory '$($PublishPath.Replace("'", "''"))' -WindowStyle Hidden -RedirectStandardOutput '$($stdoutLog.Replace("'", "''"))' -RedirectStandardError '$($stderrLog.Replace("'", "''"))'
"@

$powershell = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"
$encodedCommand = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
$action = New-ScheduledTaskAction -Execute $powershell -Argument "-NoProfile -ExecutionPolicy Bypass -EncodedCommand $encodedCommand" -WorkingDirectory $ProjectRoot
$trigger = New-ScheduledTaskTrigger -AtLogOn
$settings = New-ScheduledTaskSettingsSet `
    -AllowStartIfOnBatteries `
    -DontStopIfGoingOnBatteries `
    -ExecutionTimeLimit (New-TimeSpan -Hours 0) `
    -RestartCount 3 `
    -RestartInterval (New-TimeSpan -Minutes 1)

Register-ScheduledTask `
    -TaskName $TaskName `
    -Action $action `
    -Trigger $trigger `
    -Settings $settings `
    -Description "Runs AnkiCreateCardLLM API as the current Windows user at logon." `
    -Force | Out-Null

Write-Host "Tarefa criada/atualizada: $TaskName"
Write-Host "API publicada em: $PublishPath"
Write-Host "URL local: $ApiUrl"
Write-Host "Logs: $stdoutLog / $stderrLog"
Write-Host "Para iniciar agora: Start-ScheduledTask -TaskName '$TaskName'"
