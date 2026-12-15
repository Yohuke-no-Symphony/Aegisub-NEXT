#Requires -Version 7.2
#Requires -Modules @{ ModuleName = 'Pester'; RequiredVersion = '5.7.1' }

BeforeAll {
    $repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
    Import-Module (Join-Path $repository 'scripts/publish/AegiNext.Release.psm1') -Force
}

Describe 'Automatic platform release' {
    It 'creates the native package for <Platform> <Architecture>' -ForEach @(
        @{ Platform = 'Windows'; Architecture = 'X64'; Rid = 'win-x64'; ExpectSetup = $true; Dmg = $false }
        @{ Platform = 'Windows'; Architecture = 'Arm64'; Rid = 'win-x64'; ExpectSetup = $true; Dmg = $false }
        @{ Platform = 'MacOS'; Architecture = 'Arm64'; Rid = 'osx-arm64'; ExpectSetup = $false; Dmg = $true }
        @{ Platform = 'MacOS'; Architecture = 'X64'; Rid = 'osx-x64'; ExpectSetup = $false; Dmg = $true }
    ) {
        InModuleScope AegiNext.Release -Parameters @{
            Fixture = $TestDrive; Platform = $Platform; Architecture = $Architecture
            Rid = $Rid; ExpectSetup = $ExpectSetup; Dmg = $Dmg
        } {
            Mock Get-AegiNextHost { [pscustomobject]@{ Platform = $Platform; Architecture = $Architecture } }
            Mock Invoke-AegiNextPublish {}

            Invoke-AegiNextRelease -RepositoryRoot $Fixture

            Should -Invoke Invoke-AegiNextPublish -Times 1 -Exactly -ParameterFilter {
                $RepositoryRoot -eq $Fixture -and $RuntimeIdentifier -eq $Rid -and
                [bool]$CreateInstaller -eq $ExpectSetup -and [bool]$CreateDmg -eq $Dmg -and
                (!$ExpectSetup -or $Installer -eq 'nsis') -and $Configuration -eq 'Release'
            }
        }
    }

    It 'places separate releases under the repository artifacts directory regardless of the working directory' {
        InModuleScope AegiNext.Release -Parameters @{ Fixture = $TestDrive } {
            $root = Join-Path $Fixture "repo `u{4e2d}`u{6587} with spaces"
            [IO.Directory]::CreateDirectory($root) | Out-Null
            $script:releaseOutputs = [Collections.Generic.List[string]]::new()
            Mock Get-AegiNextHost { [pscustomobject]@{ Platform = 'MacOS'; Architecture = 'Arm64' } }
            Mock Invoke-AegiNextPublish { $script:releaseOutputs.Add($OutputDirectory) }

            Push-Location -LiteralPath $Fixture
            try
            {
                Invoke-AegiNextRelease -RepositoryRoot $root
                Invoke-AegiNextRelease -RepositoryRoot $root
            }
            finally { Pop-Location }

            $script:releaseOutputs.Count | Should -Be 2
            $script:releaseOutputs[0] | Should -Not -Be $script:releaseOutputs[1]
            foreach ($output in $script:releaseOutputs)
            {
                [IO.Path]::IsPathFullyQualified($output) | Should -BeTrue
                [IO.Path]::GetRelativePath($root, $output).Replace('\', '/') |
                    Should -Match '^artifacts/releases/osx-arm64/\d{8}-\d{9}Z-[a-f0-9]{8}$'
                Test-Path -LiteralPath $output | Should -BeFalse
            }
        }
    }

    It 'forwards explicit publishing options and uses the requested output directory' {
        InModuleScope AegiNext.Release -Parameters @{ Fixture = $TestDrive } {
            Mock Get-AegiNextHost { [pscustomobject]@{ Platform = 'Windows'; Architecture = 'Arm64' } }
            Mock Invoke-AegiNextPublish {}
            $output = Join-Path $Fixture 'custom package'

            Invoke-AegiNextRelease -RepositoryRoot $Fixture -RuntimeIdentifier win-x64 -Configuration Debug `
                -Tag 'rel/stable/1.2.3.1' -Version 1.2.3.1 -OutputDirectory $output -FfmpegRoot 'sdk/ffmpeg' -SdlRoot 'sdk/sdl' `
                -LicenseDirectory 'notices' -RuntimeDependencyDirectory @('runtime/one', 'runtime/two') `
                -SigningIdentity 'test identity' -SkipBuild -Installer nano -NanoInstallerPath 'tools/nano-installer.exe' -Jobs 4

            Should -Invoke Invoke-AegiNextPublish -Times 1 -Exactly -ParameterFilter {
                $Configuration -eq 'Debug' -and $Tag -eq 'rel/stable/1.2.3.1' -and $Version -eq [version]'1.2.3.1' -and
                $OutputDirectory -eq $output -and $FfmpegRoot -eq 'sdk/ffmpeg' -and $SdlRoot -eq 'sdk/sdl' -and
                $LicenseDirectory -eq 'notices' -and $RuntimeDependencyDirectory.Count -eq 2 -and
                $RuntimeDependencyDirectory[0] -eq 'runtime/one' -and $RuntimeDependencyDirectory[1] -eq 'runtime/two' -and
                $SigningIdentity -eq 'test identity' -and $SkipBuild -and $Installer -eq 'nano' -and $NanoInstallerPath -eq 'tools/nano-installer.exe' -and $Jobs -eq 4
            }
        }
    }

    It 'translates Force=<Force> into the internal test packaging option' -TestCases @(
        @{ Force = $true }
        @{ Force = $false }
    ) {
        param($Force)
        InModuleScope AegiNext.Release -Parameters @{ Fixture = $TestDrive; Force = $Force } {
            param($Fixture, $Force)
            Mock Get-AegiNextHost { [pscustomobject]@{ Platform = 'Windows'; Architecture = 'X64' } }
            Mock Invoke-AegiNextPublish { $script:forwardedReleaseArguments = @{} + $PesterBoundParameters }

            Invoke-AegiNextRelease -RepositoryRoot $Fixture -Tag 'rel/beta/1.2.3.99' -Force:$Force -NsisPath 'tools/makensis.exe'

            $script:forwardedReleaseArguments.NsisPath | Should -Be 'tools/makensis.exe'
            $script:forwardedReleaseArguments.Tag | Should -Be 'rel/beta/1.2.3.99'
            $script:forwardedReleaseArguments.ContainsKey('Force') | Should -BeFalse
            $script:forwardedReleaseArguments.ContainsKey('AllowMissingTag') | Should -Be $Force
            if ($Force)
            {
                $script:forwardedReleaseArguments.AllowMissingTag | Should -BeTrue
            }
        }
    }

    It 'rejects unsupported <Platform> hosts before publishing' -ForEach @(@{ Platform = 'Linux' }, @{ Platform = 'Unknown' }) {
        InModuleScope AegiNext.Release -Parameters @{ Fixture = $TestDrive; Platform = $Platform } {
            Mock Get-AegiNextHost { [pscustomobject]@{ Platform = $Platform; Architecture = 'X64' } }
            Mock Invoke-AegiNextPublish {}

            { Invoke-AegiNextRelease -RepositoryRoot $Fixture } | Should -Throw '*Unsupported release host*'
            Should -Invoke Invoke-AegiNextPublish -Times 0 -Exactly
            Test-Path -LiteralPath (Join-Path $Fixture 'artifacts') | Should -BeFalse
        }
    }

    It 'rejects Windows installer options for macOS releases before publishing' {
        InModuleScope AegiNext.Release -Parameters @{ Fixture = $TestDrive } {
            Mock Get-AegiNextHost { [pscustomobject]@{ Platform = 'MacOS'; Architecture = 'Arm64' } }
            Mock Invoke-AegiNextPublish {}

            { Invoke-AegiNextRelease -RepositoryRoot $Fixture -Installer nano } | Should -Throw '*Windows only*'
            { Invoke-AegiNextRelease -RepositoryRoot $Fixture -NsisPath 'makensis.exe' } | Should -Throw '*Windows only*'
            Should -Invoke Invoke-AegiNextPublish -Times 0 -Exactly
        }
    }

    It 'rejects cross-platform targets before publishing' {
        InModuleScope AegiNext.Release -Parameters @{ Fixture = $TestDrive } {
            Mock Get-AegiNextHost { [pscustomobject]@{ Platform = 'MacOS'; Architecture = 'Arm64' } }
            Mock Invoke-AegiNextPublish {}

            { Invoke-AegiNextRelease -RepositoryRoot $Fixture -RuntimeIdentifier win-x64 } |
                Should -Throw '*does not match this build host*'
            Should -Invoke Invoke-AegiNextPublish -Times 0 -Exactly
        }
    }

    It 'does not hide packaging failures' {
        InModuleScope AegiNext.Release -Parameters @{ Fixture = $TestDrive } {
            Mock Get-AegiNextHost { [pscustomobject]@{ Platform = 'MacOS'; Architecture = 'Arm64' } }
            Mock Invoke-AegiNextPublish { throw 'disk image failed' }

            { Invoke-AegiNextRelease -RepositoryRoot $Fixture } | Should -Throw '*disk image failed*'
        }
    }
}

Describe 'Release command line entry point' {
    BeforeEach {
        $entryRoot = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        $moduleDirectory = Join-Path $entryRoot 'scripts/publish'
        [IO.Directory]::CreateDirectory($moduleDirectory) | Out-Null
        Copy-Item -LiteralPath (Join-Path $repository 'release.ps1') -Destination $entryRoot
        @'
function Invoke-AegiNextRelease
{
    param($RepositoryRoot, [string] $Tag, [version] $Version, [switch] $Force, [switch] $SkipBuild, [string] $Installer, $NsisPath, $NanoInstallerPath, $OutputDirectory)
    if ($NanoInstallerPath -eq 'fail') { throw 'release fixture failure' }
    $record = @{} + $PSBoundParameters
    if ($PSBoundParameters.ContainsKey('Version')) { $record.Version = $Version.ToString() }
    if ($PSBoundParameters.ContainsKey('Force')) { $record.Force = [bool]$Force }
    $record.SkipBuild = [bool]$SkipBuild
    $record | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $RepositoryRoot 'arguments.json')
}
Export-ModuleMember -Function Invoke-AegiNextRelease
'@ | Set-Content -LiteralPath (Join-Path $moduleDirectory 'AegiNext.Release.psm1') -Encoding utf8NoBOM
        $script:releasePwsh = (Get-Process -Id $PID).Path
    }

    It 'runs from another directory and forwards the root, version and switches' {
        $null = & $script:releasePwsh -NoProfile -File (Join-Path $entryRoot 'release.ps1') -Tag 'rel/beta/2.3.4.0' -Version 2.3.4.0 -SkipBuild -NsisPath 'tools/makensis.exe'
        $LASTEXITCODE | Should -Be 0
        $arguments = Get-Content -LiteralPath (Join-Path $entryRoot 'arguments.json') -Raw | ConvertFrom-Json
        $arguments.RepositoryRoot | Should -Be $entryRoot
        $arguments.Tag | Should -Be 'rel/beta/2.3.4.0'
        $arguments.Version | Should -Be '2.3.4.0'
        $arguments.NsisPath | Should -Be 'tools/makensis.exe'
        $arguments.PSObject.Properties.Name | Should -Not -Contain 'Installer'
        $arguments.SkipBuild | Should -BeTrue
        $arguments.PSObject.Properties.Name | Should -Not -Contain 'Force'
    }

    It 'forwards -Installer <Choice> together with -Force and an explicit tag' -TestCases @(
        @{ Choice = 'nsis' }
        @{ Choice = 'nano' }
    ) {
        param($Choice)
        $output = & $script:releasePwsh -NoProfile -File (Join-Path $entryRoot 'release.ps1') -Force -Installer $Choice -Tag 'rel/beta/1.2.3.99' -SkipBuild 2>&1
        $LASTEXITCODE | Should -Be 0 -Because ($output | Out-String)
        $arguments = Get-Content -LiteralPath (Join-Path $entryRoot 'arguments.json') -Raw | ConvertFrom-Json
        $arguments.Force | Should -BeTrue
        $arguments.Installer | Should -BeExactly $Choice
        $arguments.Tag | Should -Be 'rel/beta/1.2.3.99'
        $arguments.SkipBuild | Should -BeTrue
    }

    It 'rejects invalid installer names before starting the release' {
        $PSNativeCommandUseErrorActionPreference = $false
        $output = & $script:releasePwsh -NoProfile -File (Join-Path $entryRoot 'release.ps1') -Installer invalid 2>&1
        $LASTEXITCODE | Should -Not -Be 0
        ($output | Out-String) | Should -Match 'Installer'
        Test-Path -LiteralPath (Join-Path $entryRoot 'arguments.json') | Should -BeFalse
    }

    It 'returns a nonzero exit code and reports the packaging error' {
        $PSNativeCommandUseErrorActionPreference = $false
        $output = & $script:releasePwsh -NoProfile -File (Join-Path $entryRoot 'release.ps1') -Installer nano -NanoInstallerPath fail 2>&1
        $LASTEXITCODE | Should -Be 1
        ($output | Out-String) | Should -Match 'release fixture failure'
    }
}

Describe 'Windows release installer selection' {
    BeforeAll {
        $entryRoot = Join-Path $TestDrive 'release with installer'
        $build = [IO.Directory]::CreateDirectory((Join-Path $entryRoot 'scripts/build')).FullName
        $publish = [IO.Directory]::CreateDirectory((Join-Path $entryRoot 'scripts/publish')).FullName
        Copy-Item -LiteralPath (Join-Path $repository 'release.ps1') -Destination $entryRoot
        Copy-Item -Path (Join-Path $repository 'scripts/publish/*.ps*1') -Destination $publish
        Copy-Item -Path (Join-Path $repository 'scripts/build/*.ps1') -Destination $build
        @'
function Get-AegiNextHost { [pscustomobject]@{ Platform = 'Windows'; Architecture = 'X64' } }
function Get-AegiNextRuntimeIdentifier { 'win-x64' }
function Get-AegiNextBuildVersion
{
    param([switch] $AllowMissingTag)
    if (!$AllowMissingTag) { throw 'Expected -Force to enable test packaging.' }
    [pscustomobject]@{ ProductVersion = '1.2.3-beta.1' }
}
function Find-AegiNextCommand { param($Name) throw "Installer lookup: $Name" }
'@ | Set-Content -LiteralPath (Join-Path $build 'AegiNext.Build.psm1') -Encoding utf8NoBOM
    }

    It 'passes the release choice through to <Compiler> discovery' -TestCases @(
        @{ Flags = @(); Compiler = 'makensis' }
        @{ Flags = @('-Installer', 'nsis'); Compiler = 'makensis' }
        @{ Flags = @('-Installer', 'nano'); Compiler = 'nano-installer' }
    ) {
        param($Flags, $Compiler)
        $PSNativeCommandUseErrorActionPreference = $false
        $pwsh = (Get-Process -Id $PID).Path
        $output = & $pwsh -NoProfile -File (Join-Path $entryRoot 'release.ps1') -Tag rel/beta/1.2.3.1 -Force @Flags 2>&1
        $LASTEXITCODE | Should -Be 1
        ($output | Out-String).Trim() | Should -BeExactly "Installer lookup: $Compiler"
    }
}
