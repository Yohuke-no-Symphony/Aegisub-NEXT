#Requires -Version 7.2

. (Join-Path $PSScriptRoot 'AegiNext.Nsis.ps1')
. (Join-Path $PSScriptRoot 'AegiNext.NanoInstaller.ps1')

function Assert-AegiNextInstallerSelection
{
    param([ValidateSet('nsis', 'nano')][string] $Installer = 'nsis', [string] $NsisPath, [string] $NanoInstallerPath)
    if ($Installer -ne 'nsis' -and $NsisPath) { throw '-NsisPath cannot be used with -Installer nano.' }
    if ($Installer -ne 'nano' -and $NanoInstallerPath) { throw '-NanoInstallerPath requires -Installer nano.' }
}
