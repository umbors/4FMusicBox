param([switch]$Install)

$ErrorActionPreference = 'Stop'

function Test-VirtualCable {
    $device = Get-CimInstance -ClassName Win32_PnPEntity -Filter "PNPClass='MEDIA' AND Name='VB-Audio Virtual Cable'" |
        Where-Object Present | Select-Object -First 1
    return $null -ne $device
}

$stage = $null
try {
    if (Test-VirtualCable) { exit 0 }
    if (-not $Install) { exit 10 }

    $temp = (Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName
    $stage = [IO.Directory]::CreateDirectory((Join-Path $temp ('sifeng-vbcable-' + [guid]::NewGuid().ToString('N'))))
    $archive = Join-Path $stage.FullName 'VBCABLE_Driver_Pack46.zip'
    $driverFiles = Join-Path $stage.FullName 'driver'
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $url = 'https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip'
    Invoke-WebRequest -UseBasicParsing -Uri $url -MaximumRedirection 0 -TimeoutSec 90 -OutFile $archive

    $hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
    if ($hash -ne 'BC44E8974191A5A2427D6C979E2DAB08DBB09925F3F435DFA2F0BA3E45B6EB90') {
        throw 'The VB-CABLE package checksum did not match.'
    }
    Expand-Archive -LiteralPath $archive -DestinationPath $driverFiles
    $installer = Join-Path $driverFiles 'VBCABLE_Setup_x64.exe'
    $signature = Get-AuthenticodeSignature -LiteralPath $installer
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Thumbprint -ne 'A77952D93229D0EC36E2543081EEA7D125732B9C') {
        throw 'The VB-Audio installer signature could not be verified.'
    }

    if (Test-VirtualCable) { exit 0 }
    try {
        $process = Start-Process -FilePath $installer -WorkingDirectory $driverFiles -Verb RunAs -Wait -PassThru
    } catch {
        $cause = $_.Exception.GetBaseException()
        if ($cause -is [ComponentModel.Win32Exception] -and $cause.NativeErrorCode -eq 1223) { exit 10 }
        throw
    }
    if ($process.ExitCode -in 1641, 3010 -or (Test-VirtualCable)) { exit 20 }
    exit 10
} catch {
    Write-Error $_ -ErrorAction Continue
    exit 1
} finally {
    if ($stage -and $stage.Parent.FullName.TrimEnd('\') -eq $temp.TrimEnd('\')) {
        Remove-Item -LiteralPath $stage.FullName -Recurse -Force -ErrorAction SilentlyContinue
    }
}
