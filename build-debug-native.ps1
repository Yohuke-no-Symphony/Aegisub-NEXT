#Requires -Version 7.2
<#
.SYNOPSIS
Builds Debug media native libraries, the Whisper runtime, and the matching managed workbench.
.DESCRIPTION
Runs build.ps1 with Workbench / Debug to prepare Whisper and build Decoder, Audio and
Export before the managed build stages the native dependencies in the application output.
.EXAMPLE
pwsh -NoProfile -File ./build-debug-native.ps1
.EXAMPLE
pwsh -NoProfile -File ./build-debug-native.ps1 -CheckEnvironment
.EXAMPLE
pwsh -NoProfile -File ./build-debug-native.ps1 -RunTests -TestProjects Media
#>
[CmdletBinding()]
param(
    [switch] $CheckEnvironment,
    [switch] $InstallDependencies,
    [string] $FfmpegRoot,
    [string] $SdlRoot,
    [ValidateSet('osx-arm64', 'osx-x64', 'win-x64')]
    [string] $RuntimeIdentifier,
    [switch] $RunTests,
    [ValidateSet('Core', 'Application', 'SubtitleFormats', 'Rendering', 'Media', 'Cli', 'Desktop', 'Desktop.Ui')]
    [string[]] $TestProjects = @('Core', 'Application', 'SubtitleFormats', 'Rendering', 'Media', 'Cli', 'Desktop'),
    [ValidateRange(1, 128)]
    [int] $Jobs = 2,
    [string] $ReportPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$parameters = @{} + $PSBoundParameters
$parameters.Target = 'Workbench'
$parameters.Configuration = 'Debug'
& (Join-Path $PSScriptRoot 'build.ps1') @parameters
exit $LASTEXITCODE
