# Install the just-packed tool from a local-only feed, then export its registered command tree.
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$PackageDirectory = 'XrmSync/nupkg'
)
$ErrorActionPreference = 'Stop'
$packages = @(Get-ChildItem $PackageDirectory -Filter '*.nupkg' -File)
if ($packages.Count -ne 1) { throw 'Expected exactly one packaged XrmSync tool.' }
$zip = [IO.Compression.ZipFile]::OpenRead($packages[0].FullName)
try {
    $manifest = @($zip.Entries | Where-Object { $_.FullName -like '*.nuspec' })
    if ($manifest.Count -ne 1) { throw 'Expected one package manifest.' }
    $reader = [IO.StreamReader]::new($manifest[0].Open())
    try { [xml]$xml = $reader.ReadToEnd() } finally { $reader.Dispose() }
    $packageId = [string]$xml.package.metadata.id
    $version = [string]$xml.package.metadata.version
    if ($packageId -cne 'XrmSync' -or -not $version) { throw 'Unexpected tool package.' }
} finally { $zip.Dispose() }

New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
$output = (Resolve-Path $OutputDirectory).Path
$feed = Join-Path $output 'feed'
New-Item -ItemType Directory -Path $feed | Out-Null
Copy-Item $packages[0].FullName $feed
# No configured remote feeds or previously cached tool package can replace this build.
$config = Join-Path $output 'NuGet.Config'
[xml]$nuget = '<configuration><packageSources><clear/><add key="release" value=""/></packageSources></configuration>'
$nuget.configuration.packageSources.add.value = $feed
$nuget.Save($config)
$toolPath = Join-Path $output 'tool'
$cache = Join-Path $output 'packages'
$previousPackages = $env:NUGET_PACKAGES
$previousPlan = $env:XRMSYNC_HELP_PLAN_PATH
try {
    $env:NUGET_PACKAGES = $cache
    dotnet tool install $packageId --version $version --tool-path $toolPath --configfile $config --no-cache
    if ($LASTEXITCODE -ne 0) { throw 'Local packaged tool installation failed.' }
    $cli = Join-Path $toolPath $(if ($IsWindows) { 'xrmsync.exe' } else { 'xrmsync' })
    $plan = Join-Path $output 'help-invocations.json'
    $env:XRMSYNC_HELP_PLAN_PATH = $plan
    & $cli
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $plan)) { throw 'Command-tree export failed.' }
} finally {
    $env:NUGET_PACKAGES = $previousPackages
    $env:XRMSYNC_HELP_PLAN_PATH = $previousPlan
}
if ($env:GITHUB_ENV) {
    "FLIGHTCONTROL_CLI=$cli", "FLIGHTCONTROL_HELP_PLAN=$plan" | Out-File $env:GITHUB_ENV -Append -Encoding utf8
}
Write-Host "Installed packaged CLI: $cli"
Write-Host "Generated help plan: $plan"
