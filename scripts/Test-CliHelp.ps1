# Validate the already-built package with the authenticated, off-repository FlightControl helper.
param(
    [Parameter(Mandatory)][string]$HelperPath,
    [string]$PackageDirectory = 'XrmSync/nupkg'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$helper = (Resolve-Path $HelperPath).Path
$workflow = Get-Content (Join-Path $root '.github/workflows/release.yml') -Raw
$pin = [regex]::Match($workflow, 'CLI_HELP_SHA256: ([a-f0-9]{64})').Groups[1].Value
if (-not $pin -or (Get-FileHash $helper -Algorithm SHA256).Hash.ToLowerInvariant() -cne $pin) {
    throw 'Helper does not match the pinned workflow SHA-256; refusing to run it.'
}
$temp = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString())
$originalLocation = Get-Location
$previousGitHubEnv = $env:GITHUB_ENV
$previousPlan = $env:XRMSYNC_HELP_PLAN_PATH
try {
    $commit = git -C $root rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw 'Cannot determine local commit.' }
    $env:GITHUB_ENV = $null
    $env:XRMSYNC_HELP_PLAN_PATH = $null
    & "$PSScriptRoot/Prepare-CliHelp.ps1" -OutputDirectory $temp -PackageDirectory $PackageDirectory
    $cli = Join-Path $temp $(if ($IsWindows) { 'tool/xrmsync.exe' } else { 'tool/xrmsync' })
    $planPath = Join-Path $temp 'help-invocations.json'
    $asset = Join-Path $temp 'flightcontrol-cli-help.json'
    # A clean cwd avoids local configuration being present during public help capture.
    Set-Location $temp
    node $helper $planPath $asset $cli 'v1.2.3-local-check' $commit
    if ($LASTEXITCODE -ne 0) { throw 'Packaged CLI help capture failed.' }
    $plan = Get-Content $planPath -Raw | ConvertFrom-Json -NoEnumerate
    $result = Get-Content $asset -Raw | ConvertFrom-Json
    if ($result.tag -cne 'v1.2.3-local-check' -or $result.commit -cne $commit) { throw 'Wrong help asset provenance.' }
    if ($result.entries.Count -ne $plan.Count) { throw 'Incomplete help capture.' }
    for ($i = 0; $i -lt $plan.Count; $i++) {
        if (($result.entries[$i].invocation -join ' ') -cne ($plan[$i] -join ' ') -or
            [string]::IsNullOrWhiteSpace($result.entries[$i].output)) { throw 'Help invocation/output mismatch.' }
        Write-Host "PASS: $($plan[$i] -join ' ')"
    }
    Write-Host 'PASS: checksum; exact locally packaged CLI; root/nested help; asset tag/commit and coverage'
} finally {
    Set-Location $originalLocation
    $env:GITHUB_ENV = $previousGitHubEnv
    $env:XRMSYNC_HELP_PLAN_PATH = $previousPlan
    Remove-Item -Recurse -Force $temp -ErrorAction SilentlyContinue
}
