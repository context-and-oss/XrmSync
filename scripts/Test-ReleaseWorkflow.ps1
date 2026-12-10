# Offline regression checks using temporary metadata/packages and a mocked gh (no publishing).
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$temp = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString())
New-Item -ItemType Directory -Path $temp | Out-Null
$originalLocation = Get-Location
try {
    $notes = Join-Path $temp 'tag-notes.md'
    $script = Join-Path $PSScriptRoot 'Set-ReleaseMetadata.ps1'
    $body = '# No version heading required' + "`r`n`r`n" + 'Unicode: æøå 🚀; literal $(touch INJECTED) & <xml>' + "`r`n"
    [IO.File]::WriteAllText($notes, $body, [Text.UTF8Encoding]::new($false))
    foreach ($version in @('2.3.4', '2.3.5-preview.28')) {
        & $script -Version $version -ReleaseNotesPath $notes -RootPath $temp
        [xml]$xml = Get-Content (Join-Path $temp 'ReleaseMetadata.props')
        if ($xml.Project.PropertyGroup.Version -cne $version) { throw 'Wrong package version' }
        if ([Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $temp 'CHANGELOG.md'))) -cne [Convert]::ToBase64String([IO.File]::ReadAllBytes($notes))) { throw 'Notes bytes changed' }
    }
    foreach ($case in @(@('9.9.9', ''), @('', $notes), @('v1.2.3', $notes), @('1.2.3+build', $notes))) {
        $failed = $false
        try { & $script -Version $case[0] -ReleaseNotesPath $case[1] -RootPath $temp } catch { $failed = $true }
        if (-not $failed) { throw 'Invalid/missing release metadata was accepted' }
    }
    $blank = Join-Path $temp 'blank.md'
    ' ' | Set-Content $blank
    $failed = $false
    try { & $script -Version '1.2.3' -ReleaseNotesPath $blank -RootPath $temp } catch { $failed = $true }
    if (-not $failed) { throw 'Blank annotation was accepted' }
    & $script -RootPath $temp
    if ((Test-Path (Join-Path $temp 'ReleaseMetadata.props')) -or (Test-Path (Join-Path $temp 'CHANGELOG.md'))) { throw 'Development build reused release metadata' }
    Write-Host 'PASS: tag versions; exact annotation bytes; invalid/blank metadata rejected; development cleanup'

    # Verify archive inspection and failure cases with disposable package fixtures.
    $packageDir = Join-Path $temp 'packages'
    New-Item -ItemType Directory $packageDir | Out-Null
    function New-TestPackage([string]$version, [string]$body, [bool]$withNotes = $true) {
        $path = Join-Path $packageDir 'tool.nupkg'
        Remove-Item $path -ErrorAction SilentlyContinue
        $zip = [IO.Compression.ZipFile]::Open($path, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($entry in @(@('tool.nuspec', "<package><metadata><version>$version</version></metadata></package>"), @('CHANGELOG.md', $body))) {
                if ($entry[0] -eq 'CHANGELOG.md' -and -not $withNotes) { continue }
                $writer = [IO.StreamWriter]::new($zip.CreateEntry($entry[0]).Open(), [Text.UTF8Encoding]::new($false))
                try { $writer.Write($entry[1]) } finally { $writer.Dispose() }
            }
        } finally { $zip.Dispose() }
    }
    $verify = Join-Path $PSScriptRoot 'Verify-ReleasePackage.ps1'
    New-TestPackage '2.3.4' $body
    & $verify -Version '2.3.4' -ReleaseNotesPath $notes -PackageDirectory $packageDir
    foreach ($case in @(@('2.3.5', $body, $true), @('2.3.4', 'changed notes', $true), @('2.3.4', $body, $false))) {
        New-TestPackage $case[0] $case[1] $case[2]
        $failed = $false
        try { & $verify -Version '2.3.4' -ReleaseNotesPath $notes -PackageDirectory $packageDir } catch { $failed = $true }
        if (-not $failed) { throw 'Missing/changed package notes or wrong version was accepted' }
    }
    Write-Host 'PASS: packaged changelog/version validation and rejection cases'

    # Parse every existing workflow PowerShell block without executing feed publication.
    $workflow = Get-Content (Join-Path $root '.github/workflows/release.yml') -Raw
    $blocks = @([regex]::Split($workflow, '(?m)^      - ') | Where-Object { $_ -match '(?m)^        shell: pwsh\r?$' } | ForEach-Object {
        [regex]::Matches($_, '(?m)^        run: \|\r?\n((?:          .*\r?\n|\s*\r?\n)+)')
    })
    foreach ($block in $blocks) {
        $body = $block.Groups[1].Value -replace '(?m)^          ', ''
        $tokens = $null; $errors = $null
        [void][Management.Automation.Language.Parser]::ParseInput($body, [ref]$tokens, [ref]$errors)
        if ($errors.Count) { throw ($errors | Out-String) }
    }
    if ($blocks.Count -ne 2) { throw 'Expected NuGet and GitHub Release PowerShell blocks' }
    $release = [scriptblock]::Create(($blocks[1].Groups[1].Value -replace '(?m)^          ', ''))
    Set-Location $temp
    New-Item -ItemType Directory 'XrmSync/nupkg' | Out-Null
    New-Item -ItemType File 'XrmSync/nupkg/tool.nupkg', 'XrmSync/nupkg/tool.snupkg' | Out-Null
    $env:RUNNER_TEMP = $temp
    $env:GITHUB_REPOSITORY = 'test/offline'
    $env:CLI_HELP_ASSET = Join-Path $temp 'flightcontrol-cli-help.json'
    '{}' | Set-Content $env:CLI_HELP_ASSET
    '# Literal notes $(never execute)' | Set-Content (Join-Path $temp 'flightcontrol-release-notes.md')
    # This function shadows the real CLI. No gh request is made by these checks.
    function gh {
        $script:ghArgs = @($args)
        $global:LASTEXITCODE = $script:ghExitCode
    }
    $script:ghExitCode = 0
    foreach ($version in @('1.2.3', '1.2.3-preview.28')) {
        $env:RELEASE_VERSION = $version
        $env:GITHUB_REF_NAME = "v$version"
        & $release
        $actual = $script:ghArgs
        if ($actual[0] -ne 'release' -or $actual[1] -ne 'create' -or $actual[2] -ne "v$version") { throw 'Wrong release/tag' }
        foreach ($required in @('--verify-tag', '--notes-file', '--repo', 'test/offline')) {
            if ($required -notin $actual) { throw "Missing $required" }
        }
        foreach ($extension in @('nupkg', 'snupkg')) {
            if (-not ($actual | Where-Object { [IO.Path]::GetFileName($_) -eq "tool.$extension" })) { throw "Missing $extension asset" }
        }
        if ($env:CLI_HELP_ASSET -notin $actual) { throw 'Missing CLI help release asset' }
        if ($actual[$actual.IndexOf('--notes-file') + 1] -ne (Join-Path $temp 'flightcontrol-release-notes.md')) { throw 'Wrong notes file' }
        if (('--prerelease' -in $actual) -ne $version.Contains('-')) { throw 'Wrong prerelease policy' }
        if (('--latest=false' -in $actual) -ne $version.Contains('-')) { throw 'Wrong latest policy' }
        foreach ($forbidden in @('--draft', '--clobber', '--generate-notes', '--target')) {
            if ($forbidden -in $actual) { throw "Unexpected $forbidden" }
        }
    }
    $helpAsset = $env:CLI_HELP_ASSET
    foreach ($missing in @('', (Join-Path $temp 'missing.json'))) {
        $env:CLI_HELP_ASSET = $missing
        $script:ghArgs = @()
        $failed = $false
        try { & $release } catch { $failed = $true }
        if (-not $failed -or $script:ghArgs.Count) { throw 'Release accepted missing help asset' }
    }
    $env:CLI_HELP_ASSET = $helpAsset
    $script:ghExitCode = 1 # e.g. GitHub refuses an already existing release
    $failed = $false
    try { & $release } catch { $failed = $true }
    if (-not $failed) { throw 'GitHub Release failure was ignored' }
    Write-Host 'PASS: workflow PowerShell syntax; package/help assets/notes/flags; missing-help rejection; gh failure propagation'
} finally {
    Set-Location $originalLocation
    Remove-Item -Recurse -Force $temp
}
