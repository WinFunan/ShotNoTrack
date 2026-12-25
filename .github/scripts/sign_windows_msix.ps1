[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$PackagePath,

    [Parameter(Mandatory = $true)]
    [string]$CertificateThumbprint,

    [string]$TimestampUrl = 'https://timestamp.digicert.com',

    [switch]$VerifySignature
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$timestampUri = $null
if (-not [Uri]::TryCreate($TimestampUrl, [UriKind]::Absolute, [ref]$timestampUri) -or
    $timestampUri.Scheme -ne 'https') {
    throw "TimestampUrl must be an absolute https:// URL (for example https://timestamp.digicert.com). Received '$TimestampUrl'."
}

$normalizedThumbprint = ($CertificateThumbprint -replace '\s', '').ToUpperInvariant()
if ($normalizedThumbprint -notmatch '^[0-9A-F]{40}$') {
    throw 'CertificateThumbprint must be a 40-character SHA-1 thumbprint.'
}

if (-not (Test-Path -LiteralPath $PackagePath -PathType Leaf)) {
    throw "Package not found: $PackagePath"
}
$resolvedPackage = (Resolve-Path -LiteralPath $PackagePath).Path
if ([IO.Path]::GetExtension($resolvedPackage) -ne '.msix') {
    throw "Package must be an .msix file: $resolvedPackage"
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

$signTool = Find-WindowsSdkTool -ToolName 'signtool.exe'
Write-Host "Signing $resolvedPackage with certificate thumbprint $normalizedThumbprint..."
& $signTool sign /fd SHA256 /sha1 $normalizedThumbprint /tr $TimestampUrl /td SHA256 $resolvedPackage
if ($LASTEXITCODE -ne 0) {
    throw "signtool sign failed with exit code $LASTEXITCODE."
}

if ($VerifySignature) {
    & $signTool verify /pa /v $resolvedPackage
    if ($LASTEXITCODE -ne 0) {
        throw "signtool verify failed with exit code $LASTEXITCODE."
    }
}

$hash = (Get-FileHash -LiteralPath $resolvedPackage -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Host "Signed MSIX: $resolvedPackage"
Write-Host "SHA-256: $hash"
