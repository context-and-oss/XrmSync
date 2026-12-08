# Prepare build metadata from a validated annotated tag; never parse archived notes.
param(
    [string]$Version = '',
    [string]$ReleaseNotesPath = '',
    [string]$RootPath = (Split-Path $PSScriptRoot -Parent)
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path $RootPath).Path
$propsPath = Join-Path $root 'ReleaseMetadata.props'
$changelogPath = Join-Path $root 'CHANGELOG.md'
if (-not $Version -and -not $ReleaseNotesPath) {
    # CI/manual/local development builds must not reuse old release metadata.
    Remove-Item $propsPath, $changelogPath -Force -ErrorAction SilentlyContinue
    Write-Host 'Development build: using 0.0.0-dev, without release notes.'
    return
}
$number = '(0|[1-9][0-9]*)'
$identifier = '(0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)'
if (-not $Version -or $Version -cnotmatch "\A$number\.$number\.$number(-$identifier(\.$identifier)*)?\z" -or -not $ReleaseNotesPath) {
    throw 'Release builds require both a FlightControl version and an annotation Markdown file.'
}
$notes = (Resolve-Path $ReleaseNotesPath).Path
if ([string]::IsNullOrWhiteSpace([IO.File]::ReadAllText($notes))) {
    throw 'The annotated tag has no release notes.'
}
# Copy bytes, not parsed/interpolated text. The exact same source feeds GitHub Release.
if ($notes -ne $changelogPath) { [IO.File]::Copy($notes, $changelogPath, $true) }
[xml]$props = '<Project><PropertyGroup><Version/><FlightControlRelease>true</FlightControlRelease></PropertyGroup></Project>'
$props.Project.PropertyGroup.Version = $Version
$props.Save($propsPath)
Write-Host "Prepared release $Version with annotation as packaged CHANGELOG.md."
