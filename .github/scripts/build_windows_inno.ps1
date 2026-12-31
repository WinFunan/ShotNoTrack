[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64',

    [string]$Version = '',
    [string]$DisplayVersion = '',
    [string]$OutputDirectory = '',
    [string]$IsccPath = '',
    [string]$CertificatePath = '',
    [string]$CertificatePassword = '',
    [string]$CertificateThumbprint = '',
    [string]$TimestampUrl = 'https://timestamp.digicert.com',
    [switch]$SkipPublish,
    [switch]$VerifySignature
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$desktopProject = Join-Path $repoRoot 'ShotNoTrack.Desktop\ShotNoTrack.Desktop.csproj'
$issPath = Join-Path $repoRoot 'ShotNoTrack.Desktop\Packaging\InnoSetup\ShotNoTrack.iss'

$timestampUri = $null
if (-not [Uri]::TryCreate($TimestampUrl, [UriKind]::Absolute, [ref]$timestampUri) -or
    $timestampUri.Scheme -ne 'https') {
    throw "TimestampUrl must be an absolute https:// URL (for example https://timestamp.digicert.com). Received '$TimestampUrl'."
}
if (-not [string]::IsNullOrWhiteSpace($CertificateThumbprint) -and
    -not [string]::IsNullOrWhiteSpace($CertificatePath)) {
    throw 'Specify either -CertificateThumbprint or -CertificatePath, not both.'
}
if (-not [string]::IsNullOrWhiteSpace($CertificateThumbprint) -and
    $CertificateThumbprint -notmatch '^[0-9A-Fa-f]{40}$') {
    throw 'CertificateThumbprint must be a 40-character SHA-1 thumbprint.'
}

if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $repoRoot 'artifacts\windows'
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    $projectText = Get-Content -LiteralPath $desktopProject -Raw
    $match = [regex]::Match($projectText, '<Version>([^<]+)</Version>')
    if (-not $match.Success) {
        throw "Could not read <Version> from $desktopProject; pass -Version explicitly."
    }
    $Version = $match.Groups[1].Value.Trim()
}

$versionParts = @($Version.Split('.'))
if ($versionParts.Count -lt 2 -or $versionParts.Count -gt 4) {
    throw "Version '$Version' must have 2 to 4 numeric parts."
}
foreach ($part in $versionParts) {
    $parsed = 0
    if (-not [int]::TryParse($part, [ref]$parsed) -or $parsed -lt 0) {
        throw "Version '$Version' must contain only numeric parts."
    }
}
while ($versionParts.Count -lt 4) {
    $versionParts += '0'
}
$versionInfoVersion = $versionParts -join '.'

$archAllowed = switch ($Runtime) {
    'win-x64' { 'x64compatible' }
    'win-arm64' { 'arm64' }
    default { throw "Unsupported runtime '$Runtime'." }
}
$archInstall64 = $archAllowed

function Find-Iscc {
    param([string]$ExplicitPath)
    if (-not [string]::IsNullOrWhiteSpace($ExplicitPath)) {
        if (-not (Test-Path -LiteralPath $ExplicitPath -PathType Leaf)) {
            throw "ISCC.exe not found at $ExplicitPath."
        }
        return (Resolve-Path -LiteralPath $ExplicitPath).Path
    }

    $command = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
    if ($command) {
        return $command.Source
    }

    $candidates = @(
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
    )
    foreach ($candidate in $candidates) {
        if (-not [string]::IsNullOrWhiteSpace($candidate) -and (Test-Path -LiteralPath $candidate -PathType Leaf)) {
            return $candidate
        }
    }

    throw 'Could not find ISCC.exe. Install Inno Setup 6 or pass -IsccPath.'
}

function Find-SignTool {
    $command = Get-Command 'signtool.exe' -ErrorAction SilentlyContinue
    if ($command) {
        return $command.Source
    }

    $roots = @(
        (Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'),
        (Join-Path $env:ProgramFiles 'Windows Kits\10\bin')
    )
    foreach ($root in $roots) {
        if ([string]::IsNullOrWhiteSpace($root) -or -not (Test-Path -LiteralPath $root)) {
            continue
        }

        $versions = Get-ChildItem -LiteralPath $root -Directory -ErrorAction SilentlyContinue | Sort-Object {
            try { [version]$_.Name } catch { [version]'0.0' }
        } -Descending
        foreach ($versionDirectory in $versions) {
            foreach ($toolArch in @('x64', 'x86')) {
                $candidate = Join-Path $versionDirectory.FullName "$toolArch\signtool.exe"
                if (Test-Path -LiteralPath $candidate) {
                    return $candidate
                }
            }
        }
    }

    throw 'Could not find signtool.exe. Install the Windows SDK or add it to PATH.'
}

New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$layout = Join-Path $OutputDirectory "layout-inno-$Runtime"
$packagesDir = Join-Path $OutputDirectory 'packages'
New-Item -ItemType Directory -Force -Path $packagesDir | Out-Null

if (-not $SkipPublish) {
    if (Test-Path -LiteralPath $layout) {
        Remove-Item -LiteralPath $layout -Recurse -Force
    }

    Write-Host "Publishing ShotNoTrack.Desktop ($Runtime, self-contained) for Inno Setup..."
    $publishArgs = @(
        'publish', $desktopProject,
        '-c', 'Release',
        '-r', $Runtime,
        '--self-contained', 'true',
        '-o', $layout,
        "-p:Version=$Version",
        '-p:DebugType=None',
        '-p:DebugSymbols=false'
    )
    if (-not [string]::IsNullOrWhiteSpace($DisplayVersion)) {
        $publishArgs += "-p:ShotNoTrackDisplayVersion=$($DisplayVersion.Trim())"
    }
    & dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE."
    }
}

if (-not (Test-Path -LiteralPath $layout)) {
    throw "Publish layout not found at $layout. Run without -SkipPublish first."
}

# Keep license/notice texts and LGPL corresponding-source offer beside the
# installed binary, matching the existing MSIX payload.
$layoutLicenses = Join-Path $layout 'licenses'
New-Item -ItemType Directory -Force -Path $layoutLicenses | Out-Null
foreach ($licenseFile in 'LICENSE', 'COPYING', 'COPYING.LESSER', 'NOTICE', 'LICENSING.md', 'GPL-ADDITIONAL-PERMISSIONS.md') {
    $sourceLicense = Join-Path $repoRoot $licenseFile
    if (Test-Path -LiteralPath $sourceLicense) {
        Copy-Item -LiteralPath $sourceLicense -Destination (Join-Path $layoutLicenses $licenseFile) -Force
    }
}
foreach ($rootLegalFile in 'NOTICE', 'LICENSE') {
    $sourceLegal = Join-Path $repoRoot $rootLegalFile
    if (Test-Path -LiteralPath $sourceLegal) {
        Copy-Item -LiteralPath $sourceLegal -Destination (Join-Path $layout $rootLegalFile) -Force
    }
}
$secileDir = Join-Path $repoRoot 'ShotNoTrack.Desktop\ThirdParty\secile'
if (Test-Path -LiteralPath $secileDir) {
    $secileLicenseDir = Join-Path $layoutLicenses 'secile'
    New-Item -ItemType Directory -Force -Path $secileLicenseDir | Out-Null
    Get-ChildItem -LiteralPath $secileDir -File | Where-Object { $_.Name -match 'LICENSE|README' } | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $secileLicenseDir $_.Name) -Force
    }
}

$sourceCommit = $env:GITHUB_SHA
if ([string]::IsNullOrWhiteSpace($sourceCommit)) {
    try {
        $sourceCommit = (& git -C $repoRoot rev-parse HEAD 2>$null | Select-Object -First 1).Trim()
    } catch {
        $sourceCommit = ''
    }
}
$sourceCommit = "$sourceCommit".Trim()
$repositoryUrl = 'https://github.com/WinFunan/ShotNoTrack'
$sourceReference = if ($sourceCommit -match '^[0-9a-fA-F]{40}$') { $sourceCommit } else { 'uncommitted working tree (not a release build)' }
$sourceArchive = if ($sourceCommit -match '^[0-9a-fA-F]{40}$') { "$repositoryUrl/archive/$sourceCommit.tar.gz" } else { $repositoryUrl }
$sourceOffer = @"
Shot No Track — Corresponding Source Notice / 对应源码提供说明

This installer includes ShotNoTrack.Core, licensed under LGPL-3.0-or-later,
and ShotNoTrack / ShotNoTrack.Desktop, licensed under LicenseRef-WinFunan-Partial-1.1.
The complete corresponding source for this build is available from:

  Repository: $repositoryUrl
  Commit:     $sourceReference
  Archive:    $sourceArchive

If you received this binary without the corresponding source and the link above
is unavailable, contact the project maintainer through the repository issue tracker
to obtain the corresponding source as required by LGPL-3.0-or-later section 6.

本安装包包含以 LGPL-3.0-or-later 许可的 ShotNoTrack.Core，以及以
LicenseRef-WinFunan-Partial-1.1 许可的 ShotNoTrack / ShotNoTrack.Desktop。
本构建对应的完整源码可从上述仓库地址、提交或归档链接获取；如链接不可用，
请通过仓库 issue 联系维护者获取 LGPL-3.0-or-later 第 6 条要求的对应源码。
"@
Set-Content -LiteralPath (Join-Path $layoutLicenses 'SOURCE-OFFER.txt') -Value $sourceOffer -Encoding utf8

$outputBaseFilename = "ShotNoTrack-$Version-$Runtime-setup"
$iscc = Find-Iscc -ExplicitPath $IsccPath
Write-Host "Compiling Inno Setup installer with $iscc..."
$isccArgs = @(
    '/Qp',
    "/DAppVersion=$Version",
    "/DVersionInfoVersion=$versionInfoVersion",
    "/DSourceDir=$layout",
    "/DOutputDir=$packagesDir",
    "/DOutputBaseFilename=$outputBaseFilename",
    "/DRepoRoot=$repoRoot",
    "/DArchAllowed=$archAllowed",
    "/DArchInstall64=$archInstall64",
    $issPath
)
& $iscc @isccArgs
if ($LASTEXITCODE -ne 0) {
    throw "ISCC failed with exit code $LASTEXITCODE."
}

$setupPath = Join-Path $packagesDir "$outputBaseFilename.exe"
if (-not (Test-Path -LiteralPath $setupPath -PathType Leaf)) {
    throw "Inno Setup installer was not produced: $setupPath"
}

if (-not [string]::IsNullOrWhiteSpace($CertificateThumbprint) -or
    -not [string]::IsNullOrWhiteSpace($CertificatePath)) {
    $signTool = Find-SignTool
    Write-Host "Signing $setupPath..."
    if (-not [string]::IsNullOrWhiteSpace($CertificateThumbprint)) {
        & $signTool sign /fd SHA256 /sha1 $CertificateThumbprint.ToUpperInvariant() /tr $TimestampUrl /td SHA256 $setupPath
    } else {
        if (-not (Test-Path -LiteralPath $CertificatePath)) {
            throw "Signing certificate not found: $CertificatePath"
        }
        & $signTool sign /fd SHA256 /f $CertificatePath /p $CertificatePassword /tr $TimestampUrl /td SHA256 $setupPath
    }
    if ($LASTEXITCODE -ne 0) {
        throw "signtool sign failed with exit code $LASTEXITCODE."
    }

    if ($VerifySignature) {
        & $signTool verify /pa /v $setupPath
        if ($LASTEXITCODE -ne 0) {
            throw "signtool verify failed with exit code $LASTEXITCODE."
        }
    }
} else {
    Write-Warning 'No -CertificateThumbprint or -CertificatePath supplied; produced an unsigned Inno Setup installer.'
}

$hash = (Get-FileHash -LiteralPath $setupPath -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -LiteralPath "$setupPath.sha256" -Value "$hash  $([System.IO.Path]::GetFileName($setupPath))" -Encoding ascii
Write-Host "Inno Setup installer: $setupPath"
Write-Host "SHA-256: $hash"
