$ErrorActionPreference = 'Stop'
$minimumVersion = [version]'14.44.35211.0'
# Microsoft's unchanged installer ships inside setup, next to this script (scripts/fetch-vc-redist.sh
# fetches it from https://aka.ms/vs/17/release/vc_redist.x64.exe at build time), so setup needs no internet.
$installer = Join-Path $PSScriptRoot 'vc_redist.x64.exe'
$expectedSha256 = 'CC0FF0EB1DC3F5188AE6300FAEF32BF5BEEBA4BDD6E8E445A9184072096B713B'

function Get-InstalledVcRuntimeVersion {
    # NSIS is a 32-bit process. Read the real 64-bit registry view even if it
    # starts 32-bit PowerShell; the default HKLM: drive can be redirected.
    $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey(
        [Microsoft.Win32.RegistryHive]::LocalMachine,
        [Microsoft.Win32.RegistryView]::Registry64)
    try {
        $runtime = $base.OpenSubKey('SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64')
        if ($null -eq $runtime) { return $null }
        try {
            $installed = $runtime.GetValue('Installed', 0)
            $rawVersion = [string]$runtime.GetValue('Version', '')
            if ($installed -ne 1 -or [string]::IsNullOrWhiteSpace($rawVersion)) {
                return $null
            }
            $parsed = [version]'0.0'
            if (-not [version]::TryParse($rawVersion.TrimStart('v'), [ref]$parsed)) {
                return $null
            }
            return $parsed
        }
        finally { $runtime.Dispose() }
    }
    finally { $base.Dispose() }
}

$installed = Get-InstalledVcRuntimeVersion
if ($null -ne $installed -and $installed -ge $minimumVersion) {
    Write-Output "Microsoft Visual C++ x64 runtime $installed is already installed."
    exit 0
}

# Verify the bundled installer is Microsoft's pinned, signed file before running it.
try {
    if (-not (Test-Path -LiteralPath $installer -PathType Leaf)) {
        throw 'The Microsoft Visual C++ installer is missing from setup. Download setup again.'
    }
    $actualSha256 = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash
    if ($actualSha256 -ne $expectedSha256) {
        throw 'The bundled Microsoft installer checksum does not match the pinned release. No installer was executed.'
    }
    $signature = Get-AuthenticodeSignature -LiteralPath $installer
    if ($signature.Status -ne 'Valid' -or $null -eq $signature.SignerCertificate -or
        $signature.SignerCertificate.Subject -notmatch '(^|,)\s*O=Microsoft Corporation\s*(,|$)') {
        throw 'Windows could not verify the Microsoft installer signature. No installer was executed.'
    }

    # The parent setup is already elevated. /passive displays Microsoft's
    # progress UI; /norestart prevents a surprise reboot during app setup.
    $process = Start-Process -FilePath $installer -ArgumentList '/install','/passive','/norestart' -Wait -PassThru
    if ($process.ExitCode -notin @(0, 1638, 3010)) {
        throw "Microsoft Visual C++ prerequisite installer failed with exit code $($process.ExitCode)."
    }
    $installed = Get-InstalledVcRuntimeVersion
    if ($null -eq $installed -or $installed -lt $minimumVersion) {
        throw "Microsoft Visual C++ prerequisite returned $($process.ExitCode), but version $minimumVersion or later was not confirmed in the x64 runtime registry."
    }
    if ($process.ExitCode -eq 3010) {
        Write-Output "Microsoft Visual C++ x64 runtime $installed installed. Restart Windows before using capture."
        exit 3010
    }
    Write-Output "Microsoft Visual C++ x64 runtime $installed is ready."
    exit 0
}
catch {
    Write-Output $_.Exception.Message
    exit 1
}
