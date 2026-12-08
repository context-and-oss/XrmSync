# Local build, test, and pack script mirroring the CI pipeline
param(
    [string]$Configuration = "Debug",
    [string]$Output = "XrmSync/nupkg",
    [string]$Version = "",
    [string]$ReleaseNotesPath = ""
)

$ErrorActionPreference = "Stop"

$rootPath = Join-Path $PSScriptRoot ..
$csprojPath = Join-Path $rootPath "XrmSync/XrmSync.csproj"
$testsPath = Join-Path $rootPath "Tests"

Write-Host "=== XrmSync Build & Pack ===" -ForegroundColor Cyan
Write-Host "Configuration: $Configuration" -ForegroundColor Gray
Write-Host "Output: $Output" -ForegroundColor Gray

# Prepare optional release metadata; no arguments means a development build.
& "$PSScriptRoot/Set-ReleaseMetadata.ps1" -Version $Version -ReleaseNotesPath $ReleaseNotesPath

# 2. Restore dependencies
Write-Host "`nRestoring dependencies..." -ForegroundColor Yellow
dotnet restore $csprojPath
if ($LASTEXITCODE -ne 0) { Write-Error "Failed to restore dependencies" }

dotnet restore $testsPath
if ($LASTEXITCODE -ne 0) { Write-Error "Failed to restore test dependencies" }

# 3. Build
Write-Host "`nBuilding..." -ForegroundColor Yellow
dotnet build $csprojPath --no-restore --configuration $Configuration
if ($LASTEXITCODE -ne 0) { Write-Error "Build failed" }

dotnet build $testsPath --no-restore --configuration $Configuration
if ($LASTEXITCODE -ne 0) { Write-Error "Test build failed" }

# 4. Test
Write-Host "`nRunning tests..." -ForegroundColor Yellow
dotnet test $testsPath --no-build --configuration $Configuration --verbosity normal
if ($LASTEXITCODE -ne 0) { Write-Error "Tests failed" }

# 5. Pack
Write-Host "`nPacking NuGet package..." -ForegroundColor Yellow
dotnet pack $csprojPath --no-build --configuration $Configuration --output $Output
if ($LASTEXITCODE -ne 0) { Write-Error "Pack failed" }

if ($Version) {
    & "$PSScriptRoot/Verify-ReleasePackage.ps1" -Version $Version -ReleaseNotesPath $ReleaseNotesPath -PackageDirectory $Output
}

Write-Host "`nDone! Package output: $Output" -ForegroundColor Green
