[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64',

    [string]$Version = '',
    [string]$DisplayVersion = '',
    [string]$PackageName = 'WinFunan.ShotNoTrack',
    [string]$Publisher = 'CN=WinFunan',
    [string]$PublisherDisplayName = 'WinFunan',
    [string]$DisplayName = 'Shot No Track',
    [string]$ShortName = 'Shot No Track',
    [string]$Description = 'Local-first deniable encrypted vault and privacy camera',
    [string]$OutputDirectory = '',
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
$templatePath = Join-Path $repoRoot 'ShotNoTrack.Desktop\Packaging\Package.appxmanifest.template'
$packagingAssets = Join-Path $repoRoot 'ShotNoTrack.Desktop\Packaging\Assets'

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
    throw "CertificateThumbprint must be a 40-character SHA-1 thumbprint."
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
$msixVersion = $versionParts -join '.'

$arch = switch ($Runtime) {
    'win-x64' { 'x64' }
    'win-arm64' { 'arm64' }
    default { throw "Unsupported runtime '$Runtime'." }
}

function Find-WindowsSdkTool {
    param([Parameter(Mandatory = $true)][string]$ToolName)

    $command = Get-Command $ToolName -ErrorAction SilentlyContinue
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
                $candidate = Join-Path $versionDirectory.FullName "$toolArch\$ToolName"
                if (Test-Path -LiteralPath $candidate) {
                    return $candidate
                }
            }
        }
    }

    throw "Could not find $ToolName. Install the Windows SDK (makeappx/signtool) or add it to PATH."
}

function ConvertTo-XmlText {
    param([Parameter(Mandatory = $true)][string]$Value)
    return [System.Security.SecurityElement]::Escape($Value)
}

New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$layout = Join-Path $OutputDirectory "layout-$Runtime"
$packagesDir = Join-Path $OutputDirectory 'packages'
New-Item -ItemType Directory -Force -Path $packagesDir | Out-Null

# Ship the self-sign/install helper next to the package in the unsigned CI
# artifact. It self-signs only the .msix in its own extracted artifact folder,
# trusts the generated certificate in LocalMachine\Root and installs the MSIX.
$installerScriptSource = Join-Path $repoRoot 'ShotNoTrack.Desktop\Packaging\SelfSignAndInstallMsix.bat'
if (-not (Test-Path -LiteralPath $installerScriptSource -PathType Leaf)) {
    throw "Desktop MSIX installer helper not found: $installerScriptSource"
}
Copy-Item -LiteralPath $installerScriptSource -Destination (Join-Path $packagesDir 'SelfSignAndInstallMsix.bat') -Force

if (-not $SkipPublish) {
    if (Test-Path -LiteralPath $layout) {
        Remove-Item -LiteralPath $layout -Recurse -Force
    }

    Write-Host "Publishing ShotNoTrack.Desktop ($Runtime, self-contained)..."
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

$layoutAssets = Join-Path $layout 'Assets'
New-Item -ItemType Directory -Force -Path $layoutAssets | Out-Null
Get-ChildItem -LiteralPath $packagingAssets -Filter '*.png' -File | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $layoutAssets $_.Name) -Force
}

# Bundle project licence/notice texts and vendored MIT notices inside the MSIX
# so LGPL source/notice obligations and third-party attributions travel with the binary.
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

# Include a concrete corresponding-source offer for the LGPL-3.0-or-later Core
# distributed inside the self-contained MSIX.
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

This package includes ShotNoTrack.Core, licensed under LGPL-3.0-or-later,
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

$manifest = Get-Content -LiteralPath $templatePath -Raw
$replacements = @{
    '__IDENTITY_NAME__'         = ConvertTo-XmlText $PackageName
    '__PUBLISHER__'             = ConvertTo-XmlText $Publisher
    '__VERSION__'               = $msixVersion
    '__ARCHITECTURE__'          = $arch
    '__DISPLAY_NAME__'          = ConvertTo-XmlText $DisplayName
    '__SHORT_NAME__'            = ConvertTo-XmlText $ShortName
    '__PUBLISHER_DISPLAY_NAME__' = ConvertTo-XmlText $PublisherDisplayName
    '__DESCRIPTION__'           = ConvertTo-XmlText $Description
}
foreach ($token in $replacements.Keys) {
    $manifest = $manifest.Replace($token, $replacements[$token])
}
$manifestPath = Join-Path $layout 'AppxManifest.xml'
[System.IO.File]::WriteAllText($manifestPath, $manifest, (New-Object System.Text.UTF8Encoding($false)))

# Parse AppxManifest.xml and allowlist capabilities instead of relying on a raw
# text regex. The desktop host is local-only and must declare exactly one
# runFullTrust capability and no network/device/other capabilities.
[xml]$manifestXml = $manifest
$manifestNs = New-Object System.Xml.XmlNamespaceManager($manifestXml.NameTable)
$manifestNs.AddNamespace('pkg', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10')
$capabilityNodes = $manifestXml.SelectNodes('/pkg:Package/pkg:Capabilities/*', $manifestNs)
if ($null -eq $capabilityNodes -or $capabilityNodes.Count -eq 0) {
    throw 'AppxManifest.xml must declare the runFullTrust capability.'
}
$capabilityNames = @()
foreach ($capabilityNode in $capabilityNodes) {
    $capabilityName = $capabilityNode.GetAttribute('Name')
    if ([string]::IsNullOrWhiteSpace($capabilityName)) {
        throw 'AppxManifest.xml contains a capability without a Name attribute.'
    }
    $capabilityNames += $capabilityName
}
$unexpectedCapabilities = @($capabilityNames | Where-Object { $_ -ne 'runFullTrust' })
if ($unexpectedCapabilities.Count -gt 0) {
    throw "Forbidden capability detected in AppxManifest.xml: $($unexpectedCapabilities -join ', '). Only runFullTrust is allowed."
}
if ($capabilityNames.Count -ne 1) {
    throw 'AppxManifest.xml must declare exactly one runFullTrust capability.'
}

$msixPath = Join-Path $packagesDir "ShotNoTrack-$Version-$Runtime.msix"
if (Test-Path -LiteralPath $msixPath) {
    Remove-Item -LiteralPath $msixPath -Force
}

$makeAppx = Find-WindowsSdkTool -ToolName 'makeappx.exe'
Write-Host "Packing $msixPath..."
& $makeAppx pack /d $layout /p $msixPath /o
if ($LASTEXITCODE -ne 0) {
    throw "makeappx failed with exit code $LASTEXITCODE."
}

if (-not [string]::IsNullOrWhiteSpace($CertificateThumbprint) -or
    -not [string]::IsNullOrWhiteSpace($CertificatePath)) {
    $signTool = Find-WindowsSdkTool -ToolName 'signtool.exe'
    Write-Host "Signing $msixPath..."
    if (-not [string]::IsNullOrWhiteSpace($CertificateThumbprint)) {
        # Preferred mode: certificate/private key is already in the certificate
        # store (for example imported by CI with a SecureString password), so no
        # password is ever passed on the signtool command line.
        & $signTool sign /fd SHA256 /sha1 $CertificateThumbprint.ToUpperInvariant() /tr $TimestampUrl /td SHA256 $msixPath
    } else {
        if (-not (Test-Path -LiteralPath $CertificatePath)) {
            throw "Signing certificate not found: $CertificatePath"
        }
        & $signTool sign /fd SHA256 /f $CertificatePath /p $CertificatePassword /tr $TimestampUrl /td SHA256 $msixPath
    }
    if ($LASTEXITCODE -ne 0) {
        throw "signtool sign failed with exit code $LASTEXITCODE."
    }

    if ($VerifySignature) {
        & $signTool verify /pa /v $msixPath
        if ($LASTEXITCODE -ne 0) {
            throw "signtool verify failed with exit code $LASTEXITCODE."
        }
    }
} else {
    Write-Warning 'No -CertificateThumbprint or -CertificatePath supplied; produced an unsigned .msix that cannot be installed until signed.'
}

$hash = (Get-FileHash -LiteralPath $msixPath -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Host "MSIX: $msixPath"
Write-Host "SHA-256: $hash"
