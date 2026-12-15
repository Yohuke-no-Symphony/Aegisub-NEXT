#Requires -Version 7.2
#Requires -Modules @{ ModuleName = 'Pester'; RequiredVersion = '5.7.1' }

BeforeAll {
    $repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
    Import-Module (Join-Path $repositoryRoot 'scripts/build/AegiNext.Build.psm1') -Force
}

Describe 'Repository-wide dependency setup' {
    It 'prepares and checks the SDKs for <Platform> in one installation pass' -TestCases @(
        @{ Platform = 'MacOS'; Architecture = 'Arm64' }
        @{ Platform = 'Windows'; Architecture = 'X64' }
    ) {
        param($Platform, $Architecture)
        InModuleScope AegiNext.Build -Parameters @{ Platform = $Platform; Architecture = $Architecture; Root = $TestDrive } {
            param($Platform, $Architecture, $Root)
            $script:setupHost = [pscustomobject]@{ Platform = $Platform; Architecture = $Architecture; ProcessArchitecture = $Architecture }
            Mock Get-AegiNextHost { $script:setupHost }
            Mock Get-AegiNextEnvironment {
                $ids = if ($Target -eq 'Native') { @('libplacebo', 'molten-vk', 'vulkan-headers') } else { @('FfmpegSdk', 'SdlSdk', 'DotNetSdk') }
                if ($HostInfo.Platform -eq 'Windows') { $ids += 'MsvcRuntime' }
                [pscustomobject]@{
                    Ready = $true
                    Checks = @(foreach ($id in $ids) { Get-AegiNextCheck $id 'Ready' 'fixture' })
                    NativePrefixes = @{ cmake = 'cmake-fixture' }
                }
            }
            Mock Install-AegiNextDependency {}
            Mock Find-AegiNextCommand { 'tar-fixture' } -ParameterFilter { $Name -eq 'tar' }
            Mock Get-AegiNextWhisperVulkanSdk { if (!$AllowMissing) { 'vulkan-fixture' } }
            Mock Install-AegiNextWindowsReleaseToolchain {}
            Mock Get-AegiNextWhisperSource {}
            Mock Get-AegiNextWhisperSpirvSource {}
            Mock Get-AegiNextBuildPlan { throw 'Dependency setup must not build AegiNext.' }

            $ffmpeg = Join-Path $Root 'explicit FFmpeg [SDK]'
            Invoke-AegiNextDependencyInstall -RepositoryRoot $Root -FfmpegRoot $ffmpeg -Jobs 5 | Should -Be 0

            Should -Invoke Get-AegiNextEnvironment -Times 2 -Exactly -ParameterFilter { $Target -eq 'Workbench' }
            Should -Invoke Install-AegiNextDependency -Times 1 -Exactly -ParameterFilter {
                $Report.Checks.Id -contains 'FfmpegSdk' -and $Report.Checks.Id -contains 'SdlSdk' -and
                    $Report.Checks.Id -notcontains 'DotNetSdk' -and $FfmpegRoot -eq $ffmpeg -and $Jobs -eq 5
            }
            Should -Invoke Get-AegiNextWhisperSource -Times 1 -Exactly
            Should -Invoke Get-AegiNextBuildPlan -Times 0 -Exactly
            if ($Platform -eq 'MacOS')
            {
                Should -Invoke Get-AegiNextEnvironment -Times 2 -Exactly -ParameterFilter { $Target -eq 'Native' }
                Should -Invoke Install-AegiNextDependency -Times 1 -Exactly -ParameterFilter {
                    $Report.Checks.Id -contains 'libplacebo' -and $Report.Checks.Id -contains 'molten-vk' -and
                        $Report.Checks.Id -contains 'vulkan-headers' -and $Report.Checks.Id -notcontains 'MsvcRuntime'
                }
                Should -Invoke Install-AegiNextWindowsReleaseToolchain -Times 0 -Exactly
            }
            else
            {
                Should -Invoke Get-AegiNextEnvironment -Times 0 -Exactly -ParameterFilter { $Target -eq 'Native' }
                Should -Invoke Install-AegiNextDependency -Times 1 -Exactly -ParameterFilter {
                    $Report.Checks.Id -contains 'MsvcRuntime' -and $Report.Checks.Id -contains 'WhisperVulkanSdk'
                }
                Should -Invoke Install-AegiNextWindowsReleaseToolchain -Times 1 -Exactly -ParameterFilter { $CMake -eq 'cmake-fixture' }
                Should -Invoke Get-AegiNextWhisperSpirvSource -Times 1 -Exactly
            }
        }
    }

    It 'reports an incomplete HDR setup after installation' {
        InModuleScope AegiNext.Build -Parameters @{ Root = $TestDrive } {
            param($Root)
            Mock Get-AegiNextHost { [pscustomobject]@{ Platform = 'MacOS'; Architecture = 'Arm64'; ProcessArchitecture = 'Arm64' } }
            Mock Get-AegiNextEnvironment {
                $check = if ($Target -eq 'Native') { Get-AegiNextCheck 'libplacebo' 'Invalid' 'fixture' } else { Get-AegiNextCheck 'DotNetSdk' 'Ready' 'fixture' }
                [pscustomobject]@{ Ready = $check.Status -eq 'Ready'; Checks = @($check) }
            }
            Mock Install-AegiNextDependency {}
            Mock Get-AegiNextWhisperSource { throw 'Must report the failed check first.' }

            Invoke-AegiNextDependencyInstall -RepositoryRoot $Root | Should -Be 2

            Should -Invoke Install-AegiNextDependency -Times 1 -Exactly
            Should -Invoke Get-AegiNextEnvironment -Times 2 -Exactly -ParameterFilter { $Target -eq 'Native' }
            Should -Invoke Get-AegiNextWhisperSource -Times 0 -Exactly
        }
    }

    It 'selects a compatible system SDK alongside a newer SDK on PATH' {
        InModuleScope AegiNext.Build -Parameters @{ Root = $TestDrive } {
            param($Root)
            Mock Find-AegiNextCommand { 'path-dotnet' }
            Mock Find-AegiNextSystemDotNet { 'system-dotnet' }
            Mock Invoke-AegiNextCommand { [pscustomobject]@{ ExitCode = 145; Output = 'SDK not found' } } -ParameterFilter { $FilePath -eq 'path-dotnet' }
            Mock Invoke-AegiNextCommand { [pscustomobject]@{ ExitCode = 0; Output = '10.0.404' } } -ParameterFilter { $FilePath -eq 'system-dotnet' }

            $selection = Get-AegiNextDotNetSelection $Root '10.0.401'

            $selection.Ready | Should -BeTrue
            $selection.Command | Should -Be 'system-dotnet'
        }
    }
}

Describe 'Native modules build plan' {
    It 'builds only native modules for <Platform> in <Configuration>' -TestCases @(
        @{ Platform = 'MacOS'; Architecture = 'Arm64'; Rid = 'osx-arm64'; Configuration = 'Debug' }
        @{ Platform = 'Windows'; Architecture = 'Arm64'; Rid = 'win-x64'; Configuration = 'Release' }
    ) {
        param($Platform, $Architecture, $Rid, $Configuration)
        $hostInfo = [pscustomobject]@{ Platform = $Platform; Architecture = $Architecture; ProcessArchitecture = $Architecture }
        $prefixes = @{
            ffmpeg = 'ffmpeg-fixture'; sdl3 = 'sdl-fixture'; cmake = 'cmake'; ninja = 'ninja'; cc = 'cc'; cxx = 'cxx'; ctest = 'ctest'
            libplacebo = (Join-Path $TestDrive 'libplacebo'); 'molten-vk' = 'molten-vk'; 'vulkan-headers' = 'vulkan-headers'
        }
        $plan = @(Get-AegiNextBuildPlan -RepositoryRoot $TestDrive -Target NativeModules -Configuration $Configuration `
            -RuntimeIdentifier $Rid -HostInfo $hostInfo -NativePrefixes $prefixes -RunTests)

        $expected = @('Build decoder', 'Build audio', 'Build export')
        if ($Platform -eq 'MacOS') { $expected += 'Build native' }
        @($plan.Label -like 'Build *') | Should -Be $expected
        $plan.FilePath | Should -Not -Contain 'dotnet'
        $output = Join-Path $TestDrive "artifacts/native/$Rid/$Configuration"
        $plan.Arguments | Should -Contain "-DAEGINEXT_NATIVE_OUTPUT_DIR=$output"
    }
}

Describe 'Windows release tools' {
    It 'reuses a configured NSIS compiler and the tested x64 C++ toolchain' {
        InModuleScope AegiNext.Build -Parameters @{ Root = $TestDrive } {
            param($Root)
            Mock Get-AegiNextNanoInstallerCompiler { throw 'NSIS must not require Nano Installer.' }
            Mock Get-AegiNextNsisCompiler { [pscustomobject]@{ Path = 'makensis.exe'; Version = '3.13' } }
            Mock Test-AegiNextWindowsReleaseCompiler { [pscustomobject]@{ ExitCode = 0; Output = '' } }
            Mock Invoke-AegiNextSdkCommand { throw 'Ready tools must not be reinstalled.' }
            Mock Invoke-AegiNextWinGetInstall { throw 'Ready tools must not be reinstalled.' }

            Install-AegiNextWindowsReleaseToolchain $Root 'cmake-fixture' -NsisPath 'custom/makensis.exe'
            Should -Invoke Get-AegiNextNsisCompiler -Times 1 -Exactly -ParameterFilter { $NsisPath -eq 'custom/makensis.exe' }

            Should -Invoke Test-AegiNextWindowsReleaseCompiler -Times 1 -Exactly
            Should -Invoke Invoke-AegiNextSdkCommand -Times 0 -Exactly
            Should -Invoke Invoke-AegiNextWinGetInstall -Times 0 -Exactly
        }
    }

    It 'adds the Scoop extras bucket and installs the x64 C++ workload when missing' {
        InModuleScope AegiNext.Build -Parameters @{ Root = $TestDrive } {
            param($Root)
            Mock Get-AegiNextNanoInstallerCompiler { throw 'NSIS must not require Nano Installer.' }
            Mock Get-AegiNextNsisCompiler { if (!$AllowMissing) { [pscustomobject]@{ Path = 'makensis.exe'; Version = '3.13' } } }
            Mock Test-AegiNextWindowsReleaseCompiler {
                if ($script:vsInstallerRan) { [pscustomobject]@{ ExitCode = 0; Output = '' } }
                else { [pscustomobject]@{ ExitCode = 1; Output = 'Missing C++ compiler' } }
            }
            Mock Test-Path { $false } -ParameterFilter { $LiteralPath -like '*vswhere.exe' }
            Mock Find-AegiNextCommand { 'scoop-fixture' } -ParameterFilter { $Name -eq 'scoop' }
            Mock Invoke-AegiNextCommand { [pscustomobject]@{ ExitCode = 0; Output = 'main' } }
            Mock Invoke-AegiNextSdkCommand {}
            Mock Invoke-AegiNextWinGetInstall { $script:vsInstallerRan = $true }
            $script:vsInstallerRan = $false

            Install-AegiNextWindowsReleaseToolchain $Root 'cmake-fixture'

            Should -Invoke Invoke-AegiNextSdkCommand -Times 1 -Exactly -ParameterFilter { $Arguments -join ' ' -eq 'bucket add extras' }
            Should -Invoke Invoke-AegiNextSdkCommand -Times 1 -Exactly -ParameterFilter { $Arguments -join ' ' -eq 'install extras/nsis' }
            Should -Invoke Invoke-AegiNextWinGetInstall -Times 1 -Exactly -ParameterFilter {
                $Package -eq 'Microsoft.VisualStudio.2022.BuildTools' -and $Options[1] -like '*Microsoft.VisualStudio.Component.VC.Tools.x86.x64*'
            }
            Should -Invoke Test-AegiNextWindowsReleaseCompiler -Times 2 -Exactly
        }
    }

    It 'checks only Nano Installer when requested and does not install it via Scoop' {
        InModuleScope AegiNext.Build -Parameters @{ Root = $TestDrive } {
            param($Root)
            Mock Get-AegiNextNsisCompiler { throw 'Nano Installer must not require NSIS.' }
            Mock Get-AegiNextNanoInstallerCompiler {}
            Mock Test-AegiNextWindowsReleaseCompiler { [pscustomobject]@{ ExitCode = 0; Output = '' } }
            Mock Invoke-AegiNextSdkCommand { throw 'Must not install Nano Installer through Scoop.' }

            Install-AegiNextWindowsReleaseToolchain $Root 'cmake-fixture' -Installer nano -NanoInstallerPath 'custom/nano-installer.exe'

            Should -Invoke Get-AegiNextNanoInstallerCompiler -Times 1 -Exactly -ParameterFilter {
                $AllowMissing -and $NanoInstallerPath -eq 'custom/nano-installer.exe'
            }
            Should -Invoke Get-AegiNextNsisCompiler -Times 0 -Exactly
            Should -Invoke Test-AegiNextWindowsReleaseCompiler -Times 1 -Exactly
        }
    }

    It 'prepares the locked x64 Vulkan SDK in the project staging directory' {
        InModuleScope AegiNext.Build -Parameters @{ Root = $TestDrive } {
            param($Root)
            $hostInfo = [pscustomobject]@{ Platform = 'Windows'; Architecture = 'Arm64'; ProcessArchitecture = 'Arm64' }
            $stage = Join-Path $Root 'staged Vulkan [SDK]'
            Mock Get-AegiNextSdkArchive { 'locked-installer.exe' }
            Mock Invoke-AegiNextSdkCommand {}
            Mock Expand-AegiNextSdkArchive { throw 'The LunarG installer must use copy-only mode.' }

            Invoke-AegiNextSdkRecipe $Root $hostInfo (Get-AegiNextDependencyManifest) 'whisper-vulkan' $Root $stage 2

            Should -Invoke Get-AegiNextSdkArchive -Times 1 -Exactly -ParameterFilter {
                $Source.url -like '*1.4.350.0/windows/vulkansdk-windows-X64-1.4.350.0.exe'
            }
            Should -Invoke Invoke-AegiNextSdkCommand -Times 1 -Exactly -ParameterFilter {
                $FilePath -eq 'locked-installer.exe' -and $Arguments[0] -eq '--root' -and $Arguments[1] -eq $stage -and
                    $Arguments -contains 'copy_only=1'
            }
        }
    }
}
