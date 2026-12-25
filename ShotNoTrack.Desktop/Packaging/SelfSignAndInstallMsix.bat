@echo off
setlocal
set "SHOTNOTRACK_INSTALLER_BAT=%~f0"

powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -Command "if(-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){exit 1}"
if errorlevel 1 (
    echo Administrator privileges are required to trust the certificate and install the MSIX.
    echo Requesting elevation through User Account Control...
    powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -Command "try { Start-Process -FilePath $env:SHOTNOTRACK_INSTALLER_BAT -Verb RunAs -ErrorAction Stop; exit 0 } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }"
    if errorlevel 1 (
        echo Elevation was cancelled or failed. No changes were made.
        if not defined SHOTNOTRACK_NO_PAUSE pause
        exit /b 1
    )
    exit /b 0
)

powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -Command "$path = $env:SHOTNOTRACK_INSTALLER_BAT; $text = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8); $marker = '#' + '__SHOTNOTRACK_PS_START__'; $index = $text.IndexOf($marker); if ($index -lt 0) { [Console]::Error.WriteLine('Embedded PowerShell marker not found.'); exit 2 }; & ([ScriptBlock]::Create($text.Substring($index + $marker.Length)))"
set "RC=%ERRORLEVEL%"
echo.
if not "%RC%"=="0" (
    echo Self-sign and install failed with exit code %RC%.
) else (
    echo Self-sign and install completed.
)
if not defined SHOTNOTRACK_NO_PAUSE pause
exit /b %RC%
#__SHOTNOTRACK_PS_START__
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

function Write-Step {
    param([Parameter(Mandatory = $true)][string]$Message)
    Write-Host "==> $Message"
}

function Find-SignTool {
    $command = Get-Command 'signtool.exe' -ErrorAction SilentlyContinue
    if ($command) {
        return $command.Source
    }

    $roots = @(
        (Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'),
        (Join-Path $env:ProgramFiles 'Windows Kits\10\bin')
    ) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) -and (Test-Path -LiteralPath $_) }

    foreach ($root in $roots) {
        $versions = @(Get-ChildItem -LiteralPath $root -Directory -ErrorAction SilentlyContinue | Sort-Object {
            try { [version]$_.Name } catch { [version]'0.0' }
        } -Descending)
        foreach ($versionDirectory in $versions) {
            foreach ($toolArch in @('x64', 'x86')) {
                $candidate = Join-Path $versionDirectory.FullName (Join-Path $toolArch 'signtool.exe')
                if (Test-Path -LiteralPath $candidate -PathType Leaf) {
                    return $candidate
                }
            }
        }
        foreach ($toolArch in @('x64', 'x86')) {
            $candidate = Join-Path $root (Join-Path $toolArch 'signtool.exe')
            if (Test-Path -LiteralPath $candidate -PathType Leaf) {
                return $candidate
            }
        }
    }

    throw 'signtool.exe was not found. Install the Windows SDK (signtool) or add signtool.exe to PATH, then run this script again.'
}

function New-TemporaryCodeSigningCertificate {
    param([Parameter(Mandatory = $true)][string]$Subject)

    $common = @{
        Type = 'CodeSigningCert'
        Subject = $Subject
        CertStoreLocation = 'Cert:\CurrentUser\My'
        NotAfter = (Get-Date).AddYears(1)
        FriendlyName = 'Shot No Track CI MSIX temporary self-sign'
    }
    try {
        return New-SelfSignedCertificate @common -ErrorAction Stop
    } catch {
        $defaultError = $_.Exception.Message
        Write-Host "Default certificate provider failed ($defaultError); retrying with the legacy RSA/AES CSP..." -ForegroundColor Yellow
        $fallback = $common.Clone()
        $fallback.Provider = 'Microsoft Enhanced RSA and AES Cryptographic Provider'
        return New-SelfSignedCertificate @fallback -ErrorAction Stop
    }
}

function Read-MsixInfo {
    param([Parameter(Mandatory = $true)][string]$Path)

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $manifestEntry = $zip.Entries | Where-Object { $_.FullName -eq 'AppxManifest.xml' } | Select-Object -First 1
        if (-not $manifestEntry) {
            throw 'AppxManifest.xml is missing from the MSIX.'
        }
        $reader = New-Object System.IO.StreamReader($manifestEntry.Open())
        try {
            $manifestText = $reader.ReadToEnd()
        } finally {
            $reader.Dispose()
        }
        $hasSignature = $null -ne ($zip.Entries | Where-Object { $_.FullName -eq 'AppxSignature.p7x' } | Select-Object -First 1)
    } finally {
        $zip.Dispose()
    }

    [xml]$manifestXml = $manifestText
    $identity = $manifestXml.SelectSingleNode("/*[local-name()='Package']/*[local-name()='Identity']")
    if (-not $identity) {
        throw 'Identity element is missing from AppxManifest.xml.'
    }
    $publisher = $identity.GetAttribute('Publisher')
    if ([string]::IsNullOrWhiteSpace($publisher)) {
        throw 'Publisher is missing from AppxManifest.xml.'
    }

    return @{
        Publisher = $publisher
        HasSignature = [bool]$hasSignature
    }
}

try {
    $batPath = $env:SHOTNOTRACK_INSTALLER_BAT
    if ([string]::IsNullOrWhiteSpace($batPath)) {
        throw 'Installer script path is unavailable in the environment.'
    }
    $scriptDir = Split-Path -Parent $batPath
    $msixFiles = @(Get-ChildItem -LiteralPath $scriptDir -Filter '*.msix' -File -ErrorAction Stop | Sort-Object Name)
    if ($msixFiles.Count -eq 0) {
        throw "No .msix package was found next to this script: $scriptDir"
    }
    if ($msixFiles.Count -gt 1) {
        $names = ($msixFiles | ForEach-Object { $_.Name }) -join ', '
        throw "Multiple .msix packages were found in the script folder ($names). Keep exactly one .msix next to this script and run it again."
    }

    $msixPath = $msixFiles[0].FullName
    Write-Step "Target package: $msixPath"
    $signTool = Find-SignTool
    $info = Read-MsixInfo -Path $msixPath
    $trustedThumbprint = $null
    $trustedSubject = $null

    if ($info.HasSignature) {
        Write-Step 'The package already has an MSIX signature; verifying it before install...'
        & $signTool verify /pa /v $msixPath
        if ($LASTEXITCODE -ne 0) {
            throw 'The existing MSIX signature is not valid or trusted. Download a fresh unsigned CI MSIX artifact and run this script again.'
        }
        Write-Step 'Existing signature is valid and trusted; skipping self-signing.'
    } else {
        Write-Step "Creating temporary code-signing certificate for publisher '$($info.Publisher)'..."
        $cert = $null
        $cerPath = Join-Path ([System.IO.Path]::GetTempPath()) ('shotnotrack-msix-signer-' + [Guid]::NewGuid().ToString('N') + '.cer')
        $rootImported = $false
        try {
            $cert = New-TemporaryCodeSigningCertificate -Subject $info.Publisher
            if (-not $cert -or [string]::IsNullOrWhiteSpace($cert.Thumbprint)) {
                throw 'Failed to create a self-signed certificate.'
            }
            if ($cert.Subject -ne $info.Publisher) {
                throw "Generated certificate subject '$($cert.Subject)' does not match manifest publisher '$($info.Publisher)'."
            }
            $trustedThumbprint = $cert.Thumbprint
            $trustedSubject = $cert.Subject

            Write-Step 'Adding the certificate to LocalMachine\Root (trusted root)...'
            Export-Certificate -Cert $cert -FilePath $cerPath -Type CERT -ErrorAction Stop | Out-Null
            Import-Certificate -FilePath $cerPath -CertStoreLocation 'Cert:\LocalMachine\Root' -ErrorAction Stop | Out-Null
            $rootImported = $true

            Write-Step 'Signing the MSIX package with the self-signed certificate...'
            & $signTool sign /fd SHA256 /sha1 $cert.Thumbprint.ToUpperInvariant() $msixPath
            if ($LASTEXITCODE -ne 0) {
                throw "signtool sign failed with exit code $LASTEXITCODE."
            }

            Write-Step 'Verifying the new signature...'
            & $signTool verify /pa /v $msixPath
            if ($LASTEXITCODE -ne 0) {
                throw "signtool verify failed with exit code $LASTEXITCODE."
            }
        } catch {
            if ($rootImported -and -not [string]::IsNullOrWhiteSpace($trustedThumbprint)) {
                try {
                    Remove-Item -LiteralPath ("Cert:\LocalMachine\Root\" + $trustedThumbprint) -Force -ErrorAction Stop
                } catch {
                    Write-Host "WARNING: Could not remove the temporary root certificate $trustedThumbprint. Remove it manually." -ForegroundColor Yellow
                }
            }
            throw
        } finally {
            if (Test-Path -LiteralPath $cerPath) {
                Remove-Item -LiteralPath $cerPath -Force -ErrorAction SilentlyContinue
            }
            if ($cert -and -not [string]::IsNullOrWhiteSpace($cert.Thumbprint)) {
                Remove-Item -LiteralPath ("Cert:\CurrentUser\My\" + $cert.Thumbprint) -Force -ErrorAction SilentlyContinue
            }
        }
    }

    Write-Step 'Installing the MSIX package for the current user...'
    Add-AppxPackage -Path $msixPath -ErrorAction Stop
    Write-Step 'Installation completed successfully.'

    if (-not [string]::IsNullOrWhiteSpace($trustedThumbprint)) {
        Write-Host ''
        Write-Host "Self-signed certificate subject: $trustedSubject"
        Write-Host "Certificate thumbprint: $trustedThumbprint"
        Write-Host 'The certificate is now trusted in LocalMachine\Root for this package.'
        Write-Host 'To remove the trust later, run PowerShell as administrator:'
        Write-Host "  Remove-Item -LiteralPath 'Cert:\LocalMachine\Root\$trustedThumbprint' -Force"
    }
    exit 0
} catch {
    Write-Host ''
    Write-Host ("ERROR: " + $_.Exception.Message) -ForegroundColor Red
    exit 1
}
