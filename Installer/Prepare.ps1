param(
    [Parameter(Mandatory=$true)][string]$AppPath,
    [switch]$Elevated,
    [switch]$RemoveFirewall
)

$ErrorActionPreference = 'Stop'
$AppPath = [IO.Path]::GetFullPath($AppPath)
$sha = [Security.Cryptography.SHA256]::Create()
try {
    $pathHash = [BitConverter]::ToString($sha.ComputeHash(
        [Text.Encoding]::UTF8.GetBytes($AppPath.ToLowerInvariant()))).Replace('-','')
} finally {
    $sha.Dispose()
}
$ruleName = 'LOL-Voice-Setup-8765-' + $pathHash.Substring(0,12)

function Get-RuntimeList {
    $registration = Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\dotnet\Setup\InstalledVersions\x64' -ErrorAction SilentlyContinue
    $hostFolder = $registration.InstallLocation
    if (-not $hostFolder) {
        $hostFolder = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::ProgramFiles)) 'dotnet'
    }
    $dotnet = Join-Path $hostFolder 'dotnet.exe'
    if (Test-Path -LiteralPath $dotnet) { & $dotnet --list-runtimes }
}

function Get-MissingRuntimes {
    $list = @(Get-RuntimeList)
    if (-not ($list -match '^Microsoft\.WindowsDesktop\.App 10\.0\.\d+ \[') -or
        -not ($list -match '^Microsoft\.NETCore\.App 10\.0\.\d+ \[')) { 'windowsdesktop' }
    if (-not ($list -match '^Microsoft\.AspNetCore\.App 10\.0\.\d+ \[')) { 'aspnetcore-runtime' }
}

function Test-FirewallRule {
    $rule = Get-NetFirewallRule -Name $ruleName -ErrorAction SilentlyContinue
    if (-not $rule) { return $false }
    $program = ($rule | Get-NetFirewallApplicationFilter).Program
    $address = ($rule | Get-NetFirewallAddressFilter).RemoteAddress
    $port = $rule | Get-NetFirewallPortFilter
    return $program -eq $AppPath -and $address -eq 'Any' -and
        $port.Protocol -eq 'TCP' -and $port.LocalPort -eq '8765' -and
        $rule.Action -eq 'Allow' -and $rule.Enabled -eq 'True' -and
        $rule.Profile -eq 'Private' -and $rule.Direction -eq 'Inbound'
}

function Install-Runtimes($missing) {
    $restart = $false
    if (-not $missing) { return $restart }
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $metadata = Invoke-RestMethod -Uri 'https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json' -TimeoutSec 30
    $release = $metadata.releases | Where-Object { $_.'release-version' -eq $metadata.'latest-release' } | Select-Object -First 1
    foreach ($runtime in $missing) {
        $file = $release.$runtime.files | Where-Object { $_.rid -eq 'win-x64' -and $_.url -like '*.exe' } | Select-Object -First 1
        if (-not $file -or ([uri]$file.url).Host -ne 'builds.dotnet.microsoft.com' -or
            ([uri]$file.url).Scheme -ne 'https' -or $file.hash -notmatch '^[0-9a-fA-F]{128}$') {
            throw "Invalid official runtime metadata for $runtime."
        }

        $download = Join-Path $env:TEMP ('LOL-Voice-' + [guid]::NewGuid().ToString('N') + '.exe')
        try {
            Invoke-WebRequest -UseBasicParsing -Uri $file.url -OutFile $download -TimeoutSec 180
            if ((Get-FileHash -LiteralPath $download -Algorithm SHA512).Hash -ne $file.hash) {
                throw "Checksum did not match for $runtime."
            }
            $signature = Get-AuthenticodeSignature -LiteralPath $download
            if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'CN=Microsoft Corporation(?:,|$)') {
                throw "Microsoft signature could not be verified for $runtime."
            }
            $result = Start-Process -FilePath $download -ArgumentList '/install','/quiet','/norestart' -WindowStyle Hidden -Wait -PassThru
            if ($result.ExitCode -notin 0, 3010) { throw "$runtime returned $($result.ExitCode)." }
            $restart = $restart -or $result.ExitCode -eq 3010
        } finally {
            if (Test-Path -LiteralPath $download) { Remove-Item -LiteralPath $download }
        }
    }
    if (-not $restart -and @(Get-MissingRuntimes).Count -ne 0) { throw 'Required .NET runtimes are still missing.' }
    return $restart
}

try {
    if ($Elevated) {
        if ($RemoveFirewall) {
            $old = Get-NetFirewallRule -Name $ruleName -ErrorAction SilentlyContinue
            if ($old) { $old | Remove-NetFirewallRule }
            exit 0
        }
        $restart = Install-Runtimes @(Get-MissingRuntimes)
        if (-not (Test-FirewallRule)) {
            $rule = @{
                Name=$ruleName; DisplayName='LOL Voice (iPad)'; Enabled='True'; Profile='Private'
                Direction='Inbound'; Action='Allow'; Protocol='TCP'; LocalPort=8765
                RemoteAddress='Any'; Program=$AppPath; EdgeTraversalPolicy='Block'
            }
            if (Get-NetFirewallRule -Name $ruleName -ErrorAction SilentlyContinue) {
                $rule.NewDisplayName = $rule.DisplayName
                $rule.Remove('DisplayName')
                Set-NetFirewallRule @rule | Out-Null
            } else {
                New-NetFirewallRule @rule | Out-Null
            }
        }
        if ($restart) { exit 20 }
        exit 0
    }

    $result = 0
    $needsAdmin = if ($RemoveFirewall) {
        [bool](Get-NetFirewallRule -Name $ruleName -ErrorAction SilentlyContinue)
    } else {
        @(Get-MissingRuntimes).Count -ne 0 -or -not (Test-FirewallRule)
    }
    if ($needsAdmin) {
        $quotedPath = "'" + $AppPath.Replace("'","''") + "'"
        $command = '& {' + [IO.File]::ReadAllText($PSCommandPath) + '} -AppPath ' + $quotedPath + ' -Elevated'
        if ($RemoveFirewall) { $command += ' -RemoveFirewall' }
        $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
        $hostExe = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
        $helper = Start-Process -FilePath $hostExe -ArgumentList '-NoProfile','-EncodedCommand',$encoded -Verb RunAs -WindowStyle Hidden -Wait -PassThru
        $result = $helper.ExitCode
    }
    exit $result
} catch {
    Write-Error $_ -ErrorAction Continue
    exit 1
}
