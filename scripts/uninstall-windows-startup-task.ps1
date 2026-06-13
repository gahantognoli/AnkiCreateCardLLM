param(
    [string]$TaskName = "AnkiCreateCardLLMAutomation"
)

$ErrorActionPreference = "Stop"

$task = Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
if ($task) {
    Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false
    Write-Host "Tarefa removida: $TaskName"
}
else {
    Write-Host "Tarefa nao encontrada: $TaskName"
}
