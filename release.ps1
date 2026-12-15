#Requires -Version 7.2
<#
.SYNOPSIS
Builds a Windows installer or macOS DMG in a fresh artifacts/releases directory.
.PARAMETER Installer
Choose nsis (default) or nano for Windows releases.
.PARAMETER Force
Build a test package from HEAD with an explicit release tag that may not exist yet.
.EXAMPLE
pwsh -NoProfile -File ./release.ps1 -Tag rel/beta/1.2.3.1 -Installer nano
#>
[CmdletBinding()]
param(
    [ValidateSet('osx-arm64', 'osx-x64', 'win-x64')][string] $RuntimeIdentifier,
    [ValidateSet('Debug', 'Release')][string] $Configuration = 'Release',
    [string] $Tag,
    [switch] $Force,
    [version] $Version,
    [string] $FfmpegRoot,
    [string] $SdlRoot,
    [string] $OutputDirectory,
    [string] $LicenseDirectory,
    [string[]] $RuntimeDependencyDirectory = @(),
    [string] $SigningIdentity = '-',
    [switch] $SkipBuild,
    [ValidateSet('nsis', 'nano')][string] $Installer = 'nsis',
    [string] $NsisPath,
    [string] $NanoInstallerPath,
    [ValidateRange(1, 128)][int] $Jobs = 2
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
try
{
    Import-Module (Join-Path $PSScriptRoot 'scripts/publish/AegiNext.Release.psm1') -Force
    $arguments = @{} + $PSBoundParameters
    $arguments.RepositoryRoot = $PSScriptRoot
    Invoke-AegiNextRelease @arguments
    exit 0
}
catch
{
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
