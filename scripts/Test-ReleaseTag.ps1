# Offline regression checks for the Bash release validator in disposable Git repos.
$ErrorActionPreference = 'Stop'
$validator = Join-Path (Split-Path $PSScriptRoot -Parent) '.github/scripts/validate-release-tag.sh'
$gitExecutable = (Get-Command git -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
# Prefer Git for Windows' Bash rather than an unrelated WSL bash.exe.
$gitBash = if ($IsWindows) {
    Join-Path (Split-Path (Split-Path $gitExecutable -Parent) -Parent) 'bin/bash.exe'
} else { '' }
$bashExecutable = if ($IsWindows -and (Test-Path $gitBash)) {
    $gitBash
} else {
    (Get-Command bash -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
}
$utf8 = [Text.UTF8Encoding]::new($false)

function Invoke-TestProcess {
    param([string]$Executable, [string[]]$Arguments, [string]$InputText = '', [hashtable]$Environment = @{})
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = $Executable
    $start.WorkingDirectory = $script:testRoot
    $start.UseShellExecute = $false
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.StandardInputEncoding = $utf8
    $start.StandardOutputEncoding = $utf8
    $start.StandardErrorEncoding = $utf8
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    foreach ($key in $Environment.Keys) { $start.Environment[$key] = $Environment[$key] }
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $start
    try {
        [void]$process.Start()
        # Read both pipes concurrently, including for large annotations.
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $process.StandardInput.Write($InputText)
        $process.StandardInput.Close()
        $process.WaitForExit()
        return [pscustomobject]@{
            ExitCode = $process.ExitCode
            Stdout = $stdout.GetAwaiter().GetResult()
            Stderr = $stderr.GetAwaiter().GetResult()
        }
    } finally { $process.Dispose() }
}

function Invoke-TestGit {
    param([string[]]$Arguments, [string]$InputText = '')
    $result = Invoke-TestProcess -Executable $gitExecutable -Arguments $Arguments -InputText $InputText
    if ($result.ExitCode -ne 0) { throw "git $Arguments failed: $($result.Stderr)" }
    return $result.Stdout.Trim()
}

function New-TestAnnotatedTag {
    param([string]$Tag, [string]$Body)
    # mktag permits genuinely empty/whitespace-only annotations.
    $object = "object $script:commit`ntype commit`ntag $Tag`ntagger Local test <test@example.invalid> 1700000000 +0000`n`n$Body"
    $oid = Invoke-TestGit -Arguments @('mktag') -InputText $object
    [void](Invoke-TestGit -Arguments @('update-ref', "refs/tags/$Tag", $oid))
    return $oid
}

function Invoke-TestValidator {
    param([string]$Tag, [string]$ExpectedSha = $script:commit, [string]$Ref = "refs/tags/$Tag")
    return Invoke-TestProcess -Executable $bashExecutable -Arguments @(($validator -replace '\\', '/')) -Environment @{
        GITHUB_REF = $Ref
        GITHUB_REF_NAME = $Tag
        GITHUB_SHA = $ExpectedSha
        RUNNER_TEMP = $script:testRoot
        GITHUB_OUTPUT = $script:output
    }
}

function Assert-Rejected {
    param($Result, [string]$Message)
    if ($Result.ExitCode -eq 0) { throw 'Invalid release tag was accepted.' }
    if ($Message -and -not $Result.Stderr.Contains($Message)) { throw "Unexpected rejection: $($Result.Stderr)" }
    if (Test-Path $script:output) { throw 'Rejected tag emitted a release version.' }
}

function Test-TagCase {
    param([string]$Name, [scriptblock]$Check)
    $script:testRoot = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString())
    New-Item -ItemType Directory $script:testRoot | Out-Null
    try {
        [void](Invoke-TestGit -Arguments @('init', '-q'))
        [void](Invoke-TestGit -Arguments @('config', 'user.name', 'Local test'))
        [void](Invoke-TestGit -Arguments @('config', 'user.email', 'test@example.invalid'))
        [void](Invoke-TestGit -Arguments @('config', 'commit.gpgsign', 'false'))
        [void](Invoke-TestGit -Arguments @('config', 'tag.gpgsign', 'false'))
        [void](Invoke-TestGit -Arguments @('commit', '--allow-empty', '-qm', 'NOT the release notes'))
        $script:commit = Invoke-TestGit -Arguments @('rev-parse', 'HEAD')
        $script:output = Join-Path $script:testRoot 'output'
        $script:notes = Join-Path $script:testRoot 'flightcontrol-release-notes.md'
        & $Check
        Write-Host "PASS: $Name"
    } finally { Remove-Item -Recurse -Force $script:testRoot }
}

Test-TagCase 'stable/prerelease versions and literal Markdown' {
    foreach ($version in @('1.2.3', '1.2.3-preview.28', '2.0.0-rc.1', '0.0.0-alpha-1')) {
        Remove-Item $script:output -ErrorAction SilentlyContinue
        $body = "# Release`n`nUnicode: æøå 🚀`n" + '$(touch INJECTED)' + "`n" + '`touch INJECTED`' + "`n"
        $oid = New-TestAnnotatedTag -Tag "v$version" -Body $body
        $result = Invoke-TestValidator -Tag "v$version" -ExpectedSha $oid
        if ($result.ExitCode -ne 0) { throw $result.Stderr }
        if ([IO.File]::ReadAllText($script:notes) -cne $body) { throw 'Annotation changed.' }
        if ([IO.File]::ReadAllText($script:output) -cne "version=$version`n") { throw 'Wrong version output.' }
        if (Test-Path (Join-Path $script:testRoot 'INJECTED')) { throw 'Annotation was evaluated.' }
    }
}

Test-TagCase 'large annotation preserved' {
    $body = "# Release`n" + ("- Long release note line`n" * 10000)
    [void](New-TestAnnotatedTag -Tag 'v1.2.3' -Body $body)
    $result = Invoke-TestValidator -Tag 'v1.2.3'
    if ($result.ExitCode -ne 0) { throw $result.Stderr }
    if ([IO.File]::ReadAllText($script:notes) -cne $body) { throw 'Large annotation changed.' }
}

Test-TagCase 'lightweight tag rejected' {
    [void](Invoke-TestGit -Arguments @('tag', 'v1.2.3'))
    Assert-Rejected -Result (Invoke-TestValidator -Tag 'v1.2.3') -Message 'annotated'
}

Test-TagCase 'blank and signature-only annotations rejected' {
    foreach ($body in @('', "`n", " `t`r`n", "`n-----BEGIN PGP SIGNATURE-----`nfake`n-----END PGP SIGNATURE-----`n")) {
        [void](New-TestAnnotatedTag -Tag 'v1.2.3' -Body $body)
        Assert-Rejected -Result (Invoke-TestValidator -Tag 'v1.2.3') -Message 'no release notes'
    }
}

Test-TagCase 'wrong prefixes and invalid versions rejected' {
    foreach ($tag in @('other-v1.2.3', 'xrmsync-v1.2.3', 'v', 'v1.2', 'v01.2.3',
                       'v1.2.3+build', 'v1.2.3-01', 'v1.2.3-rc..1', 'v1.2.3-')) {
        Assert-Rejected -Result (Invoke-TestValidator -Tag $tag) -Message 'Expected'
    }
}

Test-TagCase 'branch ref rejected' {
    [void](New-TestAnnotatedTag -Tag 'v1.2.3' -Body "Notes`n")
    Assert-Rejected -Result (Invoke-TestValidator -Tag 'v1.2.3' -Ref 'refs/heads/main') -Message 'Expected'
}

Test-TagCase 'wrong checkout and moved-tag event rejected' {
    [void](New-TestAnnotatedTag -Tag 'v1.2.3' -Body "Notes`n")
    [void](Invoke-TestGit -Arguments @('commit', '--allow-empty', '-qm', 'Different commit'))
    $other = Invoke-TestGit -Arguments @('rev-parse', 'HEAD')
    foreach ($sha in @($script:commit, $other)) {
        Assert-Rejected -Result (Invoke-TestValidator -Tag 'v1.2.3' -ExpectedSha $sha) -Message 'does not match'
    }
    [void](Invoke-TestGit -Arguments @('checkout', '--detach', '-q', $script:commit))
    Assert-Rejected -Result (Invoke-TestValidator -Tag 'v1.2.3' -ExpectedSha $other) -Message 'does not match'
}
