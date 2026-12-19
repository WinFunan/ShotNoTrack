param(
    [Parameter(Mandatory = $true)]
    [string]$PackageDirectory,

    [Parameter(Mandatory = $true)]
    [string]$ExpectedVersion
)

$ErrorActionPreference = 'Stop'
try {
    Add-Type -AssemblyName System.IO.Compression.FileSystem -ErrorAction Stop
}
catch {
    # PowerShell 7 / .NET Core uses the ZipFile assembly name directly.
    Add-Type -AssemblyName System.IO.Compression.ZipFile -ErrorAction Stop
}

$nupkg = Join-Path $PackageDirectory "ShotNoTrack.Core.$ExpectedVersion.nupkg"
$snupkg = Join-Path $PackageDirectory "ShotNoTrack.Core.$ExpectedVersion.snupkg"

foreach ($path in @($nupkg, $snupkg)) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Missing package: $path"
    }
}

function Get-ZipEntryNames([string]$path) {
    $zip = [System.IO.Compression.ZipFile]::OpenRead($path)
    try {
        return @($zip.Entries | ForEach-Object { $_.FullName -replace '\\', '/' })
    }
    finally {
        $zip.Dispose()
    }
}

function Read-ZipTextEntry([string]$path, [string]$entryName) {
    $zip = [System.IO.Compression.ZipFile]::OpenRead($path)
    try {
        $entry = $zip.GetEntry($entryName)
        if ($null -eq $entry) {
            throw "Missing entry '$entryName' in $path"
        }

        $reader = New-Object System.IO.StreamReader($entry.Open())
        try {
            return $reader.ReadToEnd()
        }
        finally {
            $reader.Dispose()
        }
    }
    finally {
        $zip.Dispose()
    }
}

$nupkgEntries = Get-ZipEntryNames $nupkg
$requiredEntries = @(
    'README.md',
    'icon.png',
    'ShotNoTrack.Core.nuspec',
    'lib/net10.0/ShotNoTrack.Core.dll',
    'lib/net10.0/ShotNoTrack.Core.xml',
    'licenses/COPYING',
    'licenses/COPYING.LESSER',
    'licenses/GPL-ADDITIONAL-PERMISSIONS.md',
    'licenses/LICENSING.md',
    'licenses/NOTICE'
)
foreach ($entry in $requiredEntries) {
    if ($nupkgEntries -notcontains $entry) {
        throw "Required entry is missing from $nupkg`: $entry"
    }
}

$forbiddenPatterns = @(
    '(?i)^(?:.*/)?ShotNoTrack\.Android(?:/|\.)',
    '(?i)^(?:.*/)?ShotNoTrack\.Core\.Tests(?:/|\.)',
    '(?i)\.cs$',
    '(?i)\.pdb$',
    '(?i)Avalonia'
)
foreach ($entry in $nupkgEntries) {
    foreach ($pattern in $forbiddenPatterns) {
        if ($entry -match $pattern) {
            throw "Forbidden entry found in $nupkg`: $entry"
        }
    }
}

$nuspec = [xml](Read-ZipTextEntry $nupkg 'ShotNoTrack.Core.nuspec')
$ns = New-Object System.Xml.XmlNamespaceManager($nuspec.NameTable)
$ns.AddNamespace('n', 'http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd')

function Get-SingleNode([System.Xml.XmlNode]$document, [string]$xpath) {
    $node = $document.SelectSingleNode($xpath, $ns)
    if ($null -eq $node) {
        throw "Missing nuspec node: $xpath"
    }

    return $node
}

$id = (Get-SingleNode $nuspec '//n:metadata/n:id').InnerText
$version = (Get-SingleNode $nuspec '//n:metadata/n:version').InnerText
if ($id -ne 'ShotNoTrack.Core') {
    throw "Unexpected package id: $id"
}
if ($version -ne $ExpectedVersion) {
    throw "Package version '$version' does not match expected '$ExpectedVersion'"
}

$license = Get-SingleNode $nuspec '//n:metadata/n:license'
if ($license.type -ne 'expression' -or $license.InnerText -ne 'LGPL-3.0-or-later') {
    throw "Unexpected package license: type='$($license.type)' value='$($license.InnerText)'"
}

$readme = (Get-SingleNode $nuspec '//n:metadata/n:readme').InnerText
$icon = (Get-SingleNode $nuspec '//n:metadata/n:icon').InnerText
if ($readme -ne 'README.md' -or $icon -ne 'icon.png') {
    throw "Unexpected readme/icon metadata: readme='$readme' icon='$icon'"
}

$repository = Get-SingleNode $nuspec '//n:metadata/n:repository'
if ($repository.url -ne 'https://github.com/WinFunan/ShotNoTrack.git' -or
    $repository.commit -notmatch '^[0-9a-f]{40}$') {
    throw "Unexpected repository metadata: url='$($repository.url)' commit='$($repository.commit)'"
}

$depNodes = $nuspec.SelectNodes('//n:dependencies/n:group/n:dependency', $ns)
$depIds = @($depNodes | ForEach-Object { $_.id })
$expectedDependencies = @(
    'BouncyCastle.Cryptography',
    'Konscious.Security.Cryptography.Argon2'
)
foreach ($dependency in $expectedDependencies) {
    if ($depIds -notcontains $dependency) {
        throw "Missing package dependency: $dependency"
    }
}
if ($depIds.Count -ne $expectedDependencies.Count) {
    throw "Unexpected package dependency count: $($depIds.Count) ($($depIds -join ', '))"
}

$readmeText = Read-ZipTextEntry $nupkg 'README.md'
foreach ($needle in @(
    'LGPL-3.0-or-later',
    'multiple rounds of code self-review',
    'undergone an independent security audit',
    'sole archive location'
)) {
    if ($readmeText -notmatch [regex]::Escape($needle)) {
        throw "Package README is missing expected text: $needle"
    }
}

foreach ($licenseEntry in @(
    'licenses/COPYING',
    'licenses/COPYING.LESSER',
    'licenses/NOTICE',
    'licenses/LICENSING.md',
    'licenses/GPL-ADDITIONAL-PERMISSIONS.md'
)) {
    if ([string]::IsNullOrWhiteSpace((Read-ZipTextEntry $nupkg $licenseEntry))) {
        throw "License entry is empty: $licenseEntry"
    }
}

$snupkgEntries = Get-ZipEntryNames $snupkg
if ($snupkgEntries -notcontains 'lib/net10.0/ShotNoTrack.Core.pdb') {
    throw "Symbol package is missing lib/net10.0/ShotNoTrack.Core.pdb"
}

Write-Host "NuGet package validation OK: $id $version"
