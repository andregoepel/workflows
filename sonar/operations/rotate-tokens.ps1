#Requires -Version 5.1

param(
    [string[]]$Projects,
    [switch]$CheckOnly,
    [string]$ConfigPath = (Join-Path $HOME '.sonar-operations.json'),
    [int]$TimeoutMinutes = 100
)

$ErrorActionPreference = 'Stop'

function Invoke-SonarHost([string]$Project, [string]$Step) {
    & ssh -T -o BatchMode=yes -o ConnectTimeout=15 $config.sshHost "sudo -n bash $remoteDirectory/rotate-tokens.sh $($config.operatorLibrary) $Project $Step"
    if ($LASTEXITCODE -ne 0) { throw "$Project`: host step '$Step' failed." }
}

function Set-ConsumerSecret([string]$Project, [string]$Role, [string]$Secret) {
    $token = (Invoke-SonarHost $Project "show-$Role" | Out-String).Trim()
    if ($token -notmatch '^[A-Za-z0-9_]{20,200}$') { throw "$Project`: unexpected $Role token format." }
    foreach ($environment in $inventory.environments) {
        $token | & gh secret set $Secret --repo "$owner/$Project" --env $environment | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "$Project`: updating $environment failed. Run the script again to resume." }
    }
}

function Get-MainRun([string]$Project, [string]$Workflow, [string]$TriggerEvent) {
    # Windows PowerShell emits a JSON array as one object, so it is unrolled explicitly.
    $parsed = & gh run list --repo "$owner/$Project" --branch main --workflow $Workflow --event $TriggerEvent `
        --limit 10 --json databaseId,headSha,attempt | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0) { throw "$Project`: could not list $Workflow runs." }
    foreach ($run in $parsed) { $run }
}

function Get-Evidence($Consumer) {
    $head = (& gh api "repos/$owner/$($Consumer.project)/commits/main" | ConvertFrom-Json).sha
    foreach ($workflow in $Consumer.evidenceWorkflows) {
        $run = Get-MainRun $Consumer.project $workflow 'push' | Select-Object -First 1
        if (-not $run -or $run.headSha -ne $head) { throw "$($Consumer.project)`: $workflow has no run for the current main commit." }
        $run
    }
}

function Wait-Run([string]$Project, [long]$RunId, [int]$MinimumAttempt) {
    $deadline = (Get-Date).AddMinutes($TimeoutMinutes)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 10
        $run = & gh run view $RunId --repo "$owner/$Project" --json status,conclusion,attempt | ConvertFrom-Json
        if ($run -and $run.attempt -ge $MinimumAttempt -and $run.status -eq 'completed') {
            if ($run.conclusion -ne 'success') { throw "$Project`: run $RunId ended with '$($run.conclusion)'." }
            return
        }
    }
    throw "$Project`: run $RunId did not finish in time."
}

function Wait-NewSonarRun([string]$Project, [string]$HeadSha, [long[]]$KnownRuns) {
    for ($i = 0; $i -lt 30; $i++) {
        $run = Get-MainRun $Project 'sonar-main.yml' 'workflow_run' |
            Where-Object { $_.headSha -eq $HeadSha -and $KnownRuns -notcontains $_.databaseId } |
            Select-Object -First 1
        if ($run) { return $run.databaseId }
        Start-Sleep -Seconds 10
    }
    throw "$Project`: no new Sonar run appeared."
}

function Test-ReplacementTokens($Consumer, $Evidence) {
    $project = $Consumer.project
    $knownRuns = @(Get-MainRun $project 'sonar-main.yml' 'workflow_run' | ForEach-Object { $_.databaseId })
    foreach ($run in $Evidence) {
        & gh run rerun $run.databaseId --repo "$owner/$project" | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "$project`: run $($run.databaseId) could not be restarted." }
        Wait-Run $project $run.databaseId ($run.attempt + 1)
    }
    $sonarRun = Wait-NewSonarRun $project $Evidence[0].headSha $knownRuns
    Write-Host "$project`: APPROVE if requested: https://github.com/$owner/$project/actions/runs/$sonarRun" -ForegroundColor Yellow
    Wait-Run $project $sonarRun 1
}

$owner = 'andregoepel'
$inventory = Get-Content -Raw (Join-Path $PSScriptRoot 'token-consumers.json') | ConvertFrom-Json
$known = @($inventory.consumers | ForEach-Object { $_.project })
if (-not $Projects) { $Projects = $known }
$unknown = @($Projects | Where-Object { $known -notcontains $_ })
if ($unknown) { throw "Unknown projects: $($unknown -join ', ')" }
$consumers = @($inventory.consumers | Where-Object { $Projects -contains $_.project })

if (-not (Test-Path $ConfigPath)) { throw "Missing $ConfigPath. See docs/sonar-maintenance.md." }
$config = Get-Content -Raw $ConfigPath | ConvertFrom-Json
if ($config.sshHost -notmatch '^[A-Za-z0-9][A-Za-z0-9._@-]*$' -or $config.operatorLibrary -notmatch '^/[A-Za-z0-9._/-]+$') {
    throw "$ConfigPath needs a valid sshHost and an absolute operatorLibrary path."
}

foreach ($consumer in $consumers) {
    foreach ($run in @(Get-Evidence $consumer)) { Write-Host "$($consumer.project)`: would rerun $($run.databaseId) (attempt $($run.attempt))" }
}
& ssh -T -o BatchMode=yes -o ConnectTimeout=15 $config.sshHost "sudo -n test -r $($config.operatorLibrary)"
if ($LASTEXITCODE -ne 0) { throw 'The operator library is not readable through sudo on the Sonar host.' }
if ($CheckOnly) { Write-Host 'Check only: nothing was changed.'; return }

$remoteDirectory = (& ssh -T -o BatchMode=yes -o ConnectTimeout=15 $config.sshHost 'mktemp -d' | Out-String).Trim()
if ($LASTEXITCODE -ne 0 -or $remoteDirectory -notmatch '^/tmp/[A-Za-z0-9._-]+$') { throw 'Could not create a temporary host directory.' }
try {
    & scp -q -o BatchMode=yes (Join-Path $PSScriptRoot 'rotate-tokens.sh') "$($config.sshHost):$remoteDirectory/rotate-tokens.sh"
    if ($LASTEXITCODE -ne 0) { throw 'Uploading the host script failed.' }
    # One consumer at a time keeps within the measured Sonar capacity.
    foreach ($consumer in $consumers) {
        $evidence = @(Get-Evidence $consumer)
        Invoke-SonarHost $consumer.project 'issue' | Out-Host
        Set-ConsumerSecret $consumer.project 'scanner' $consumer.scanSecret
        Set-ConsumerSecret $consumer.project 'verifier' $consumer.verifySecret
        Test-ReplacementTokens $consumer $evidence
        Invoke-SonarHost $consumer.project 'complete' | Out-Host
    }
    Write-Host "Done: $($consumers.project -join ', ')" -ForegroundColor Green
} catch {
    Write-Host 'Stopped. Unless completion had begun, previous tokens are still valid. Run the script again to resume.' -ForegroundColor Red
    throw
} finally {
    & ssh -T -o BatchMode=yes $config.sshHost "rm -rf -- $remoteDirectory"
}
