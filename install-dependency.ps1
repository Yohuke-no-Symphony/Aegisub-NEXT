#Requires -Version 7.2
<#
.SYNOPSIS
Prepares the SDKs and tools required to build and package AegiNext on this host.
#>
[CmdletBinding()]
param(
    [string] $FfmpegRoot,
    [string] $SdlRoot,
    [ValidateSet('nsis', 'nano')][string] $Installer = 'nsis',
    [string] $NsisPath,
    [string] $NanoInstallerPath,
    [ValidateRange(1, 128)][int] $Jobs = 2
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
try
{
    Import-Module (Join-Path $PSScriptRoot 'scripts/build/AegiNext.Build.psm1') -Force
    $arguments = @{} + $PSBoundParameters
    $arguments.RepositoryRoot = $PSScriptRoot
    exit (Invoke-AegiNextDependencyInstall @arguments)
}
catch
{
    [Console]::Error.WriteLine($_.Exception.Message)
    if ($_.Exception.Data.Contains('ExitCode'))
    {
        exit ([int]$_.Exception.Data['ExitCode'])
    }
    exit 1
}
