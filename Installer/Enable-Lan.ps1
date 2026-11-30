#Requires -RunAsAdministrator

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$exe = (Resolve-Path -LiteralPath (Join-Path $root 'dist\LOL-Voice.exe')).ProviderPath
$ruleName = 'LOL-Voice-iPad-8765'
$settings = @{
    Name          = $ruleName
    DisplayName   = 'LOL Voice (iPad)'
    Description   = 'Allows web control for the soundboard on private networks.'
    Enabled       = 'True'
    Profile       = 'Private'
    Direction     = 'Inbound'
    Action        = 'Allow'
    Protocol      = 'TCP'
    LocalPort     = 8765
    RemoteAddress = 'Any'
    Program       = $exe
    EdgeTraversalPolicy = 'Block'
}

if (Get-NetFirewallRule -Name $ruleName -ErrorAction SilentlyContinue) {
    $settings.NewDisplayName = $settings.DisplayName
    $settings.Remove('DisplayName')
    Set-NetFirewallRule @settings | Out-Null
} else {
    New-NetFirewallRule @settings | Out-Null
}
