#Requires -Version 7.2
<#
.SYNOPSIS
Builds the native AegiNext modules for the current macOS or Windows host.
.EXAMPLE
pwsh -NoProfile -File ./build-native.ps1 -Configuration Debug
.EXAMPLE
pwsh -NoProfile -File ./build-native.ps1 -CheckEnvironment
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string] $Configuration = 'Release',
    [ValidateSet('osx-arm64', 'osx-x64', 'win-x64')][string] $RuntimeIdentifier,
    [string] $FfmpegRoot,
    [string] $SdlRoot,
    [switch] $CheckEnvironment,
    [switch] $RunTests,
    [string] $ReportPath,
    [ValidateRange(1, 128)][int] $Jobs = 2
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
try
{
    Import-Module (Join-Path $PSScriptRoot 'scripts/build/AegiNext.Build.psm1') -Force
    $arguments = @{} + $PSBoundParameters
    $arguments.RepositoryRoot = $PSScriptRoot
    $arguments.Target = 'NativeModules'
    $arguments.Configuration = $Configuration
    exit (Invoke-AegiNextBuild @arguments)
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
