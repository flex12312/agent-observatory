param([switch]$FixedIds)

$ErrorActionPreference = 'Stop'
$api = 'http://localhost:5080'
$batch = Get-Content -Raw -Encoding utf8 (Join-Path $PSScriptRoot 'run.json') | ConvertFrom-Json
if (-not $FixedIds) {
    $batch.projectId = [guid]::NewGuid().ToString()
}
$project = $batch.projectId
$run = $batch.events[0].runId

function Add-IfMissing($uri, $body) {
    try {
        Invoke-RestMethod -Method Post -Uri $uri -ContentType 'application/json' -Body ($body | ConvertTo-Json) | Out-Null
    }
    catch {
        if (-not $_.Exception.Response -or [int]$_.Exception.Response.StatusCode -ne 409) {
            throw
        }
    }
}

Add-IfMissing "$api/api/projects" @{ id = $project; name = 'Demo' }
Add-IfMissing "$api/api/projects/$project/runs" @{ id = $run }

$json = $batch | ConvertTo-Json -Depth 20
$eventsUrl = "$api/api/telemetry/projects/$project/runs/$run/events"
1..2 | ForEach-Object {
    $post = Invoke-RestMethod -Method Post -Uri "$api/api/telemetry/events" -ContentType 'application/json; charset=utf-8' -Body $json
    $stored = Invoke-RestMethod -Uri $eventsUrl
    [pscustomobject]@{ attempt = $_; accepted = $post.accepted; stored = $stored.events.Count }
}
Invoke-RestMethod -Method Post -Uri "$api/api/projects/$project/runs/$run/complete" -ContentType 'application/json' -Body '{"status":"succeeded"}' | Out-Null
Write-Host "Project: $project"
Write-Host "Run: $run"
