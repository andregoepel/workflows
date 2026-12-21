# Offline contract tests for rotate-tokens.ps1 with stand-ins for ssh, scp and gh.
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot 'rotate-tokens.ps1'
$configPath = Join-Path ([IO.Path]::GetTempPath()) "sonar-operations-$([Guid]::NewGuid().ToString('N')).json"
$passed = 0
$global:RotationTest = $null

function Start-Sleep { }
function scp { $global:LASTEXITCODE = 0 }
function ssh {
    $global:LASTEXITCODE = 0
    $command = $args[-1]
    if ($command -eq 'mktemp -d') { return '/tmp/tmp.test' }
    if ($command -like 'rm -rf*') { [void]$global:RotationTest.Actions.Add('cleanup'); return }
    if ($command -match ' (\S+) (issue|complete|show-scanner|show-verifier)$') {
        [void]$global:RotationTest.Actions.Add("$($Matches[1]) $($Matches[2])")
        if ($Matches[2] -like 'show-*') { return "$($Matches[2].Replace('-', '_'))_replacement" }
    }
}
function gh {
    $value = "$(@($input))"
    $global:LASTEXITCODE = 0
    $state = $global:RotationTest
    $command = $args -join ' '
    if ($command -match '^secret set (\S+) --repo andregoepel/(\S+) --env (\S+)') {
        [void]$state.Actions.Add("$($Matches[2]) $($Matches[3]) $($Matches[1])=$value")
    } elseif ($command -like 'api *commits/main') {
        '{"sha":"' + $state.Head + '"}'
    } elseif ($command -match '^run rerun (\d+)') {
        [void]$state.Actions.Add("rerun $($Matches[1])")
        $state.Reran = $true
    } elseif ($command -match '^run list .*--workflow (\S+)') {
        switch ($Matches[1]) {
            'sonar-main.yml' {
                $new = if ($state.Reran) { '{"databaseId":31,"headSha":"current","attempt":1},' }
                "[$new{`"databaseId`":30,`"headSha`":`"current`",`"attempt`":1}]"
            }
            'e2e.yml' { '[{"databaseId":20,"headSha":"current","attempt":1}]' }
            default { '[{"databaseId":10,"headSha":"current","attempt":1},{"databaseId":9,"headSha":"older","attempt":1}]' }
        }
    } elseif ($command -match '^run view (\d+)') {
        $id = $Matches[1]
        $state.Polls++
        if ($state.Polls % 2) { return '{"status":"completed","conclusion":"failure","attempt":0}' }
        $conclusion = if ($id -eq '31') { $state.SonarConclusion } else { 'success' }
        "{`"status`":`"completed`",`"conclusion`":`"$conclusion`",`"attempt`":2}"
    } else {
        throw "Unexpected gh call: $command"
    }
}

function Invoke-Rotation([hashtable]$Parameters, [string]$SonarConclusion = 'success', [string]$Head = 'current') {
    $global:RotationTest = @{ Actions = New-Object Collections.ArrayList; Reran = $false; Polls = 0; SonarConclusion = $SonarConclusion; Head = $Head }
    $failure = ''
    try { & $script -ConfigPath $configPath @Parameters 6>$null | Out-Null } catch { $failure = $_.Exception.Message }
    [pscustomobject]@{ Actions = $global:RotationTest.Actions -join '; '; Failure = $failure }
}

function Assert-Equal([string]$Name, [string]$Expected, [string]$Actual) {
    if ($Expected -cne $Actual) { throw "FAILED $Name`: expected <$Expected>, got <$Actual>" }
    $script:passed++
}

function Get-SecretActions([string]$Project, [string]$Secret, [string]$Value) {
    ('sonar-main', 'sonar-nuget-prepare', 'nuget-publish' | ForEach-Object { "$Project $_ $Secret=$Value" }) -join '; '
}

try {
    '{"sshHost":"sonar-host","operatorLibrary":"/srv/operator/common.sh"}' | Set-Content -Path $configPath -Encoding ASCII
    $coreIssued = @(
        'core issue', 'core show-scanner', (Get-SecretActions 'core' 'SONAR_SCAN_TOKEN' 'show_scanner_replacement')
        'core show-verifier', (Get-SecretActions 'core' 'SONAR_VERIFY_TOKEN' 'show_verifier_replacement'), 'rerun 10'
    ) -join '; '

    $result = Invoke-Rotation @{ Projects = 'core' }
    Assert-Equal 'success has no failure' '' $result.Failure
    Assert-Equal 'success completes after Sonar' "$coreIssued; core complete; cleanup" $result.Actions

    $result = Invoke-Rotation @{ Projects = 'core' } -SonarConclusion 'failure'
    Assert-Equal 'failed Sonar is reported' "core: run 31 ended with 'failure'." $result.Failure
    Assert-Equal 'failed Sonar never revokes previous tokens' "$coreIssued; cleanup" $result.Actions

    $result = Invoke-Rotation @{ Projects = 'app-foundation' }
    Assert-Equal 'E2E evidence is refreshed before CI' 'True' ($result.Actions -like '*rerun 20; rerun 10; app-foundation complete; cleanup')

    $result = Invoke-Rotation @{ CheckOnly = $true }
    Assert-Equal 'check only succeeds' '' $result.Failure
    Assert-Equal 'check only changes nothing' '' $result.Actions

    $result = Invoke-Rotation @{ Projects = 'core' } -Head 'newer'
    Assert-Equal 'stale evidence is reported' 'core: ci.yml has no run for the current main commit.' $result.Failure
    Assert-Equal 'stale evidence changes nothing' '' $result.Actions

    $result = Invoke-Rotation @{ Projects = 'unknown' }
    Assert-Equal 'unknown project is rejected' 'Unknown projects: unknown' $result.Failure

    '{"sshHost":"-oProxyCommand=x","operatorLibrary":"/srv/operator/common.sh"}' | Set-Content -Path $configPath -Encoding ASCII
    $result = Invoke-Rotation @{ Projects = 'core' }
    Assert-Equal 'unsafe host is rejected' 'True' ($result.Failure -like '*needs a valid sshHost*')
} finally {
    Remove-Item $configPath -ErrorAction SilentlyContinue
}
"$passed rotation checks passed."
