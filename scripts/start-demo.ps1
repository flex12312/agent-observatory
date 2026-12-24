# Starts an isolated local demonstration on Windows. Does not delete any volumes.
param([switch]$UseInstalledDependencies)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$compose = @('compose', '-p', 'agent-observatory-demo', '--env-file', '.env.example')
$previousPassword = $env:POSTGRES_PASSWORD
$previousConnection = $env:ConnectionStrings__Database
$previousEnvironment = $env:ASPNETCORE_ENVIRONMENT
$previousUrls = $env:ASPNETCORE_URLS
$previousEncoding = $OutputEncoding
$api = $null
$web = $null

function Read-Database($sql) {
    $result = $sql | & docker @compose exec -T postgres psql -X -qAt -v ON_ERROR_STOP=1 -U agent_observatory -d agent_observatory
    if ($LASTEXITCODE -ne 0) { throw 'Не удалось проверить схему демонстрационной БД.' }
    return ($result | Out-String).Trim()
}

function Wait-Http($url, $process, $name) {
    for ($attempt = 0; $attempt -lt 30; $attempt++) {
        if ($process.HasExited) { throw "$name завершился. Проверьте сообщения в его окне." }
        try {
            if ((Invoke-WebRequest -UseBasicParsing -Uri $url -TimeoutSec 2).StatusCode -eq 200) { return }
        } catch {
            Start-Sleep -Seconds 1
        }
    }
    throw "$name не ответил по адресу $url. Проверьте окно процесса."
}

Push-Location $root
try {
    foreach ($tool in @('docker', 'dotnet', 'node', 'npm.cmd')) {
        if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "Не найден $tool. См. README." }
    }

    # Use a dedicated Compose project; do not modify the user's development database.
    $env:POSTGRES_PASSWORD = 'local-development-only'
    $OutputEncoding = New-Object System.Text.UTF8Encoding($false)

    foreach ($port in @(5080, 5173)) {
        if (Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue) {
            throw "Порт $port занят. Остановите ранее запущенный API или интерфейс."
        }
    }

    $buildArgs = @('build', 'AgentObservatory.sln')
    if ($UseInstalledDependencies) { $buildArgs += '--no-restore' }
    & dotnet @buildArgs
    if ($LASTEXITCODE -ne 0) { throw 'Ошибка сборки .NET. Для первого запуска установите зависимости обычным запуском скрипта.' }

    Push-Location (Join-Path $root 'src/frontend')
    try {
        if ($UseInstalledDependencies) {
            if (-not (Test-Path 'node_modules/vite/bin/vite.js')) {
                throw 'Зависимости интерфейса не установлены. Сначала запустите скрипт без параметра.'
            }
        } else {
            & npm.cmd ci
            if ($LASTEXITCODE -ne 0) { throw 'Ошибка установки зависимостей интерфейса.' }
        }
        & npm.cmd run build
        if ($LASTEXITCODE -ne 0) { throw 'Ошибка сборки интерфейса.' }
    } finally { Pop-Location }

    $upArgs = @('up', '-d', '--wait')
    if ($UseInstalledDependencies) { $upArgs += @('--pull', 'never') }
    & docker @compose @upArgs
    if ($LASTEXITCODE -ne 0) { throw 'Не удалось запустить PostgreSQL. Возможно, порт 55432 занят другой БД.' }

    $tableCount = Read-Database "SELECT count(*) FROM information_schema.tables WHERE table_schema='public' AND table_type='BASE TABLE';"
    if ($tableCount -eq '0') {
        $dir = Join-Path $root 'src/backend/AgentObservatory.Infrastructure/Persistence/Migrations'
        foreach ($file in @('001_telemetry_events.sql', '002_projects_runs.sql', '003_telemetry_run_fk.sql', '004_telemetry_filter_indexes.sql', '005_identity_users.sql')) {
            Get-Content -Raw -Encoding utf8 (Join-Path $dir $file) |
                & docker @compose exec -T postgres psql -v ON_ERROR_STOP=1 -U agent_observatory -d agent_observatory
            if ($LASTEXITCODE -ne 0) { throw "Ошибка миграции $file. Данные не удалялись." }
        }
    } else {
        # A partial schema must be repaired explicitly; never replay migrations over existing data.
        $check = @'
SELECT CASE WHEN to_regclass('public.telemetry_events') IS NOT NULL
AND to_regclass('public.projects') IS NOT NULL AND to_regclass('public.runs') IS NOT NULL
AND to_regclass('public.ix_telemetry_events_run_type') IS NOT NULL
AND to_regclass('public.ix_telemetry_events_run_status') IS NOT NULL
AND to_regclass('public."AspNetUsers"') IS NOT NULL
AND to_regclass('public."AspNetUserClaims"') IS NOT NULL
AND to_regclass('public."AspNetUserLogins"') IS NOT NULL
AND to_regclass('public."AspNetUserTokens"') IS NOT NULL
AND EXISTS (SELECT 1 FROM pg_constraint WHERE conname='fk_telemetry_events_runs')
THEN 'ready' ELSE 'incomplete' END;
'@
        if ((Read-Database $check) -ne 'ready') {
            throw 'Обнаружена неполная схема. Миграции автоматически не повторяются. Проверьте БД по LOCAL_DEVELOPMENT.md.'
        }
    }

    $env:ConnectionStrings__Database = 'Host=127.0.0.1;Port=55432;Database=agent_observatory;Username=agent_observatory;Password=local-development-only;Timeout=3;Command Timeout=5'
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $env:ASPNETCORE_URLS = 'http://127.0.0.1:5080'
    # Launch the built processes directly, rather than wrappers with child processes.
    $api = Start-Process dotnet -ArgumentList 'bin/Debug/net10.0/AgentObservatory.Api.dll' -WorkingDirectory (Join-Path $root 'src/backend/AgentObservatory.Api') -PassThru
    Wait-Http 'http://127.0.0.1:5080/health/ready' $api 'API'
    $web = Start-Process node -ArgumentList 'node_modules/vite/bin/vite.js' -WorkingDirectory (Join-Path $root 'src/frontend') -PassThru
    Wait-Http 'http://127.0.0.1:5173/' $web 'Интерфейс'

    Write-Host 'Интерфейс: http://127.0.0.1:5173'
    Write-Host 'Демо: dotnet run --no-build --project samples/dotnet/AgentObservatory.Sample -- --interactive'
    Write-Host 'API и интерфейс запущены в отдельных окнах. Закройте их для остановки.'
    Write-Host 'БД: docker compose -p agent-observatory-demo --env-file .env.example down'
} catch {
    # Stop only the processes launched by this invocation. Keep the database and all data.
    foreach ($process in @($web, $api)) {
        if ($process -and -not $process.HasExited) {
            Stop-Process -InputObject $process -ErrorAction SilentlyContinue
        }
    }
    throw
} finally {
    $env:POSTGRES_PASSWORD = $previousPassword
    $env:ConnectionStrings__Database = $previousConnection
    $env:ASPNETCORE_ENVIRONMENT = $previousEnvironment
    $env:ASPNETCORE_URLS = $previousUrls
    $OutputEncoding = $previousEncoding
    Pop-Location
}
