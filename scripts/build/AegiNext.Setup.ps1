#Requires -Version 7.2

function Find-AegiNextSystemDotNet
{
    param([object] $HostInfo)
    if ($HostInfo.Platform -eq 'MacOS')
    {
        $candidate = '/usr/local/share/dotnet/dotnet'
        if (Test-Path -LiteralPath $candidate -PathType Leaf) { $candidate }
    }
    elseif ($HostInfo.Platform -eq 'Windows' -and $env:ProgramFiles)
    {
        $candidate = Join-Path $env:ProgramFiles 'dotnet/dotnet.exe'
        if (Test-Path -LiteralPath $candidate -PathType Leaf) { $candidate }
    }
}

function Get-AegiNextDotNetSelection
{
    param([string] $RepositoryRoot, [string] $RequiredVersion, [object] $HostInfo = (Get-AegiNextHost))
    $selection = [pscustomobject]@{ Command = $null; Ready = $false; Output = '' }
    $commands = @((Find-AegiNextCommand 'dotnet'), (Find-AegiNextSystemDotNet $HostInfo)) |
        Where-Object { $_ } | Select-Object -Unique
    foreach ($command in $commands)
    {
        $result = Invoke-AegiNextCommand $command @('--version') $RepositoryRoot
        $output = $result.Output.Trim()
        if ($result.ExitCode -eq 0 -and (Test-AegiNextSdkVersion $output $RequiredVersion))
        {
            return [pscustomobject]@{ Command = $command; Ready = $true; Output = $output }
        }
        if (!$selection.Command)
        {
            $selection.Command = $command
            $selection.Output = $output
        }
    }
    return $selection
}

function Invoke-AegiNextWinGetInstall
{
    param([string] $RepositoryRoot, [string] $Package, [string[]] $Options)
    $winget = Find-AegiNextCommand 'winget'
    if (!$winget)
    {
        throw "Windows Package Manager (WinGet) is required to install $Package. Install or enable Microsoft App Installer, then retry."
    }
    $arguments = @('install', '--id', $Package, '--exact', '--source', 'winget', '--accept-package-agreements',
        '--accept-source-agreements', '--disable-interactivity') + $Options
    Invoke-AegiNextSdkCommand $winget $arguments $RepositoryRoot
}

function Install-AegiNextDotNet
{
    param([string] $RepositoryRoot, [object] $HostInfo)
    $sdk = (Get-Content -LiteralPath (Join-Path $RepositoryRoot 'global.json') -Raw | ConvertFrom-Json).sdk
    if ($sdk.rollForward -ne 'latestPatch' -or $sdk.allowPrerelease -or !(Test-AegiNextSdkVersion $sdk.version $sdk.version))
    {
        throw 'global.json must select a stable SDK version using latestPatch before preparing dependencies.'
    }
    $major = ([version]$sdk.version).Major
    Write-Information -InformationAction Continue -MessageData "Preparing .NET SDK $($sdk.version) or a compatible stable patch..."
    if ($HostInfo.Platform -eq 'Windows')
    {
        Invoke-AegiNextWinGetInstall $RepositoryRoot "Microsoft.DotNet.SDK.$major" @('--version', $sdk.version)
    }
    else
    {
        $brew = Find-AegiNextCommand 'brew'
        if (!$brew) { throw 'Homebrew is required to install the matching .NET SDK. Install Homebrew and load brew shellenv, then retry.' }
        Invoke-AegiNextSdkCommand $brew @('install', '--cask', "dotnet-sdk@$major") $RepositoryRoot
    }
    $selection = Get-AegiNextDotNetSelection $RepositoryRoot $sdk.version -HostInfo $HostInfo
    if (!$selection.Ready)
    {
        throw "The .NET SDK installer completed, but the repository still requires $($sdk.version) in its feature band. $($selection.Output)"
    }
}

function Test-AegiNextWindowsReleaseCompiler
{
    param([string] $CMake)
    $work = [IO.Directory]::CreateTempSubdirectory('aeginext-v143-')
    try
    {
        [IO.File]::WriteAllLines((Join-Path $work.FullName 'CMakeLists.txt'), @(
            'cmake_minimum_required(VERSION 3.25)',
            'project(AegiNextCompilerCheck LANGUAGES CXX)'
        ))
        $arguments = (Get-AegiNextWhisperWindowsCompilerArgument) + @('-S', $work.FullName, '-B', (Join-Path $work.FullName 'build'))
        return Invoke-AegiNextCommand $CMake $arguments $work.FullName
    }
    finally
    {
        $work.Delete($true)
    }
}

function Install-AegiNextWindowsReleaseToolchain
{
    param([string] $RepositoryRoot, [string] $CMake, [ValidateSet('nsis', 'nano')][string] $Installer = 'nsis', [string] $NsisPath, [string] $NanoInstallerPath)
    if ($Installer -eq 'nano')
    {
        $null = Get-AegiNextNanoInstallerCompiler -RepositoryRoot $RepositoryRoot -NanoInstallerPath $NanoInstallerPath -AllowMissing
    }
    elseif (!(Get-AegiNextNsisCompiler -RepositoryRoot $RepositoryRoot -NsisPath $NsisPath -AllowMissing))
    {
        $scoop = Find-AegiNextCommand 'scoop'
        if (!$scoop) { throw 'Scoop is required to install NSIS. Install Scoop, then retry.' }
        $buckets = Invoke-AegiNextCommand $scoop @('bucket', 'list') $RepositoryRoot
        if ($buckets.ExitCode -ne 0) { throw "Could not list Scoop buckets: $($buckets.Output)" }
        if ($buckets.Output -notmatch '(?mi)^\s*extras(?:\s|$)')
        {
            Invoke-AegiNextSdkCommand $scoop @('bucket', 'add', 'extras') $RepositoryRoot
        }
        Invoke-AegiNextSdkCommand $scoop @('install', 'extras/nsis') $RepositoryRoot
        $null = Get-AegiNextNsisCompiler -RepositoryRoot $RepositoryRoot
    }

    $probe = Test-AegiNextWindowsReleaseCompiler $CMake
    if ($probe.ExitCode -eq 0) { return }

    $components = @('--add', 'Microsoft.VisualStudio.Workload.VCTools',
        '--add', 'Microsoft.VisualStudio.Component.VC.Tools.x86.x64',
        '--add', 'Microsoft.VisualStudio.Component.Windows11SDK.26100')
    $vsInstallerDirectory = if (${env:ProgramFiles(x86)}) { Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer' }
    $existing = if ($vsInstallerDirectory -and (Test-Path -LiteralPath (Join-Path $vsInstallerDirectory 'vswhere.exe') -PathType Leaf))
    {
        Invoke-AegiNextCommand (Join-Path $vsInstallerDirectory 'vswhere.exe') @('-latest', '-products', 'Microsoft.VisualStudio.Product.BuildTools',
            '-version', '[17.0,18.0)', '-property', 'installationPath') $RepositoryRoot
    }
    Write-Information -InformationAction Continue -MessageData 'Preparing Visual Studio 2022 x64 C++ Build Tools for Whisper Vulkan...'
    if ($existing -and $existing.ExitCode -eq 0 -and $existing.Output.Trim())
    {
        $setup = Join-Path $vsInstallerDirectory 'setup.exe'
        $installationPath = '"' + $existing.Output.Trim() + '"'
        $options = @('modify', '--installPath', $installationPath, '--passive', '--norestart') + $components
        $process = Start-Process -FilePath $setup -ArgumentList $options -Verb RunAs -WorkingDirectory $RepositoryRoot -Wait -PassThru -ErrorAction Stop
        if ($process.ExitCode -eq 3010) { throw 'Restart Windows to complete the Visual Studio Build Tools setup, then run install-dependency.ps1 again.' }
        if ($process.ExitCode -ne 0) { throw "Visual Studio Build Tools setup failed (exit $($process.ExitCode))." }
    }
    else
    {
        $options = @('--passive', '--wait', '--norestart') + $components
        Invoke-AegiNextWinGetInstall $RepositoryRoot 'Microsoft.VisualStudio.2022.BuildTools' @('--override', ($options -join ' '))
    }
    $probe = Test-AegiNextWindowsReleaseCompiler $CMake
    if ($probe.ExitCode -ne 0)
    {
        throw "Visual Studio 2022 x64 C++ v143 or the Windows SDK is still unavailable after installation. $($probe.Output)"
    }
}

function Invoke-AegiNextDependencyInstall
{
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $RepositoryRoot,
        [string] $FfmpegRoot,
        [string] $SdlRoot,
        [ValidateSet('nsis', 'nano')][string] $Installer = 'nsis',
        [string] $NsisPath,
        [string] $NanoInstallerPath,
        [ValidateRange(1, 128)][int] $Jobs = 2
    )
    $RepositoryRoot = (Resolve-Path -LiteralPath $RepositoryRoot).ProviderPath
    $hostInfo = Get-AegiNextHost
    if ($hostInfo.Platform -notin @('MacOS', 'Windows'))
    {
        throw "AegiNext dependency setup requires macOS or Windows. Current host: $($hostInfo.Platform)."
    }
    if (($PSBoundParameters.ContainsKey('Installer') -or $NsisPath -or $NanoInstallerPath) -and $hostInfo.Platform -ne 'Windows')
    {
        throw '-Installer, -NsisPath and -NanoInstallerPath apply to Windows only.'
    }
    Assert-AegiNextInstallerSelection -Installer $Installer -NsisPath $NsisPath -NanoInstallerPath $NanoInstallerPath

    $rid = Get-AegiNextRuntimeIdentifier -HostInfo $hostInfo
    $parameters = @{ RepositoryRoot = $RepositoryRoot; HostInfo = $hostInfo; FfmpegRoot = $FfmpegRoot; SdlRoot = $SdlRoot }
    $targets = if ($hostInfo.Platform -eq 'MacOS') { @('Workbench', 'Native') } else { @('Workbench') }
    $checks = @(foreach ($target in $targets) { (Get-AegiNextEnvironment @parameters -Target $target).Checks })
    if ($checks | Where-Object { $_.Status -eq 'Unsupported' -or ($_.Id -eq 'AppleToolchain' -and $_.Status -ne 'Ready') })
    {
        $checks | Sort-Object Id, Status, Detail -Unique | Format-Table Id, Status, Detail -Wrap | Out-Host
        return 2
    }
    if ($checks | Where-Object { $_.Id -eq 'DotNetSdk' -and $_.Status -ne 'Ready' })
    {
        Install-AegiNextDotNet $RepositoryRoot $hostInfo
    }

    $setupChecks = @($checks | Where-Object Id -ne 'DotNetSdk')
    if ($hostInfo.Platform -eq 'Windows' -and !(Get-AegiNextWhisperVulkanSdk $RepositoryRoot -HostInfo $hostInfo -AllowMissing))
    {
        $setupChecks += Get-AegiNextCheck 'WhisperVulkanSdk' 'Missing' 'Locked x64 Vulkan SDK for Whisper publishing.' 'whisper-vulkan' 'project'
    }
    $setup = [pscustomobject]@{ HostInfo = $hostInfo; Checks = $setupChecks }
    Install-AegiNextDependency -Report $setup -RepositoryRoot $RepositoryRoot -FfmpegRoot $FfmpegRoot -SdlRoot $SdlRoot -Jobs $Jobs

    $reports = @(foreach ($target in $targets) { Get-AegiNextEnvironment @parameters -Target $target })
    $reports.Checks | Sort-Object Id, Status, Detail -Unique | Format-Table Id, Status, Detail -Wrap | Out-Host
    if ($reports | Where-Object { !$_.Ready })
    {
        Write-Information -InformationAction Continue -MessageData 'Dependency setup did not complete. Resolve the failed checks above and run install-dependency.ps1 again.'
        return 2
    }
    if (!(Find-AegiNextCommand 'tar'))
    {
        throw 'tar is required to extract Whisper sources. Enable the operating system tar command and retry.'
    }
    if ($hostInfo.Platform -eq 'Windows')
    {
        $null = Get-AegiNextWhisperVulkanSdk $RepositoryRoot -HostInfo $hostInfo
        Install-AegiNextWindowsReleaseToolchain $RepositoryRoot $reports[0].NativePrefixes['cmake'] `
            -Installer $Installer -NsisPath $NsisPath -NanoInstallerPath $NanoInstallerPath
        $null = Get-AegiNextWhisperSpirvSource $RepositoryRoot
    }
    $null = Get-AegiNextWhisperSource $RepositoryRoot
    Write-Information -InformationAction Continue -MessageData "AegiNext build dependencies are ready: $rid."
    return 0
}
