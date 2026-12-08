# Fail before publication if pack lost/changed the release version or annotation.
param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$ReleaseNotesPath,
    [string]$PackageDirectory = 'XrmSync/nupkg'
)
$ErrorActionPreference = 'Stop'
$expected = [IO.File]::ReadAllBytes((Resolve-Path $ReleaseNotesPath).Path)
$packages = @(Get-ChildItem $PackageDirectory -Filter '*.nupkg' -File)
if ($packages.Count -eq 0) { throw 'No release packages found.' }
foreach ($package in $packages) {
    $zip = [IO.Compression.ZipFile]::OpenRead($package.FullName)
    try {
        $notes = $zip.GetEntry('CHANGELOG.md')
        if (-not $notes) { throw "$($package.Name) is missing CHANGELOG.md." }
        $stream = $notes.Open()
        $memory = [IO.MemoryStream]::new()
        try {
            $stream.CopyTo($memory)
            if ([Convert]::ToBase64String($memory.ToArray()) -cne [Convert]::ToBase64String($expected)) {
                throw "$($package.Name) changelog does not match the tag annotation."
            }
        } finally { $stream.Dispose(); $memory.Dispose() }
        $manifest = @($zip.Entries | Where-Object { $_.FullName -like '*.nuspec' })
        if ($manifest.Count -ne 1) { throw 'Expected one package manifest.' }
        $reader = [IO.StreamReader]::new($manifest[0].Open())
        try { [xml]$xml = $reader.ReadToEnd() } finally { $reader.Dispose() }
        if ($xml.package.metadata.version -cne $Version) { throw 'Package version does not match the tag.' }
        Write-Host "Verified $($package.Name): version and exact annotation bytes."
    } finally { $zip.Dispose() }
}
