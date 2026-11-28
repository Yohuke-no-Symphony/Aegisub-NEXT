#Requires -Version 7.2
#Requires -Modules @{ ModuleName = 'Pester'; RequiredVersion = '5.7.1' }

BeforeAll {
    $repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
    $pwsh = (Get-Process -Id $PID).Path

    function Invoke-NativeBuildFixture
    {
        param([hashtable] $Parameters = @{}, [int] $ExitCode = 0, [switch] $ThrowError)
        $request = @{ Parameters = $Parameters; ExitCode = $ExitCode; ThrowError = [bool]$ThrowError }
        Set-Content -LiteralPath (Join-Path $fixture 'request.json') -Value ($request | ConvertTo-Json -Depth 8)
        Push-Location -LiteralPath $callerDirectory
        try
        {
            $output = & $pwsh -NoProfile -File (Join-Path $fixture 'invoke.ps1') 2>&1
            $resultCode = $LASTEXITCODE
        }
        finally
        {
            Pop-Location
        }
        $capture = Join-Path $fixture 'actual.json'
        $actual = if (Test-Path -LiteralPath $capture) { Get-Content -LiteralPath $capture -Raw | ConvertFrom-Json }
        [pscustomobject]@{ ExitCode = $resultCode; Actual = $actual; Output = ($output | Out-String) }
    }
}

Describe 'Native build entry point' {
    BeforeEach {
        $fixture = Join-Path $TestDrive "repository with spaces [native] $([guid]::NewGuid())"
        $callerDirectory = Join-Path $TestDrive 'another working directory'
        $moduleDirectory = Join-Path $fixture 'scripts/build'
        [IO.Directory]::CreateDirectory($moduleDirectory) | Out-Null
        [IO.Directory]::CreateDirectory($callerDirectory) | Out-Null
        Copy-Item -LiteralPath (Join-Path $repositoryRoot 'build-native.ps1') -Destination $fixture
        Set-Content -LiteralPath (Join-Path $fixture 'invoke.ps1') -Value @'
$ErrorActionPreference = 'Stop'
$request = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'request.json') -Raw | ConvertFrom-Json -AsHashtable
$parameters = $request.Parameters
& (Join-Path $PSScriptRoot 'build-native.ps1') @parameters
exit $LASTEXITCODE
'@
        Set-Content -LiteralPath (Join-Path $moduleDirectory 'AegiNext.Build.psm1') -Value @'
function Invoke-AegiNextBuild
{
    param(
        [string] $RepositoryRoot,
        [string] $Target,
        [string] $Configuration,
        [string] $RuntimeIdentifier,
        [string] $FfmpegRoot,
        [string] $SdlRoot,
        [switch] $CheckEnvironment,
        [switch] $RunTests,
        [string] $ReportPath,
        [int] $Jobs = 2
    )
    $actual = @{
        RepositoryRoot = $RepositoryRoot; Target = $Target; Configuration = $Configuration; WorkingDirectory = (Get-Location).Path
        RuntimeIdentifier = $RuntimeIdentifier; FfmpegRoot = $FfmpegRoot; SdlRoot = $SdlRoot
        CheckEnvironment = [bool]$CheckEnvironment; RunTests = [bool]$RunTests; ReportPath = $ReportPath; Jobs = $Jobs
    }
    Set-Content -LiteralPath (Join-Path $RepositoryRoot 'actual.json') -Value ($actual | ConvertTo-Json -Depth 8)
    $request = Get-Content -LiteralPath (Join-Path $RepositoryRoot 'request.json') -Raw | ConvertFrom-Json
    if ($request.ThrowError)
    {
        $failure = [InvalidOperationException]::new('Native build fixture failed.')
        if ($request.ExitCode) { $failure.Data['ExitCode'] = $request.ExitCode }
        throw $failure
    }
    return $request.ExitCode
}
Export-ModuleMember -Function Invoke-AegiNextBuild
'@
    }

    It 'builds the Release native modules from another directory' {
        $result = Invoke-NativeBuildFixture
        $result.ExitCode | Should -Be 0 -Because $result.Output
        $result.Actual.RepositoryRoot | Should -Be $fixture
        $result.Actual.WorkingDirectory | Should -Be $callerDirectory
        $result.Actual.Target | Should -Be 'NativeModules'
        $result.Actual.Configuration | Should -Be 'Release'
        $result.Actual.RunTests | Should -BeFalse
    }

    It 'forwards Debug configuration, SDK paths and native test options' {
        $parameters = @{
            Configuration = 'Debug'; RuntimeIdentifier = 'win-x64'; RunTests = $true; Jobs = 3
            FfmpegRoot = Join-Path $TestDrive 'FFmpeg SDK [selected]'
            SdlRoot = Join-Path $TestDrive 'SDL SDK [selected]'
        }
        $result = Invoke-NativeBuildFixture -Parameters $parameters
        $result.ExitCode | Should -Be 0 -Because $result.Output
        foreach ($name in $parameters.Keys) { $result.Actual.$name | Should -Be $parameters[$name] }
    }

    It 'forwards the diagnostic switch and report path without enabling tests' {
        $report = 'reports with spaces/environment [native].json'
        $result = Invoke-NativeBuildFixture -Parameters @{ CheckEnvironment = $true; ReportPath = $report }
        $result.ExitCode | Should -Be 0 -Because $result.Output
        $result.Actual.CheckEnvironment | Should -BeTrue
        $result.Actual.ReportPath | Should -Be $report
        $result.Actual.RunTests | Should -BeFalse
    }

    It 'preserves the environment exit code' {
        (Invoke-NativeBuildFixture -ExitCode 2).ExitCode | Should -Be 2
    }

    It 'reports the native build error with process exit code <Expected>' -TestCases @(
        @{ CommandExitCode = 23; Expected = 23 }
        @{ CommandExitCode = 0; Expected = 1 }
    ) {
        param($CommandExitCode, $Expected)
        $result = Invoke-NativeBuildFixture -ExitCode $CommandExitCode -ThrowError
        $result.ExitCode | Should -Be $Expected
        $result.Output | Should -BeLike '*Native build fixture failed.*'
    }

    It 'rejects <Name> before delegating to the module' -TestCases @(
        @{ Name = 'RuntimeIdentifier'; Value = 'linux-x64' }
        @{ Name = 'Configuration'; Value = 'Profile' }
        @{ Name = 'Jobs'; Value = 0 }
        @{ Name = 'InstallDependencies'; Value = $true }
    ) {
        param($Name, $Value)
        $result = Invoke-NativeBuildFixture -Parameters @{ $Name = $Value }
        $result.ExitCode | Should -Not -Be 0
        $result.Actual | Should -BeNullOrEmpty
    }
}
