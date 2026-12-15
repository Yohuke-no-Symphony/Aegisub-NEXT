#Requires -Version 7.2
#Requires -Modules @{ ModuleName = 'Pester'; RequiredVersion = '5.7.1' }

BeforeAll {
    $repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
    Import-Module (Join-Path $repository 'scripts/publish/AegiNext.Publish.psm1') -Force
}

Describe 'Windows installer publishing boundaries' {
    BeforeEach {
        Mock Get-AegiNextBuildVersion -ModuleName AegiNext.Publish { [pscustomobject]@{ ProductVersion = '0.1.0' } }
    }
    It 'rejects installer creation on macOS before inspecting the build environment' {
        InModuleScope AegiNext.Publish {
            Mock Get-AegiNextHost { [pscustomobject]@{ Platform = 'MacOS'; Architecture = 'Arm64' } }
            Mock Get-AegiNextEnvironment { throw 'Must not inspect the build environment.' }
            { Invoke-AegiNextPublish -RepositoryRoot '.' -CreateInstaller } | Should -Throw '*CreateInstaller is only supported on Windows*'
            Should -Invoke Get-AegiNextEnvironment -Times 0 -Exactly
        }
    }

    It 'rejects mismatched installer options before looking for compilers (<ErrorText>)' -TestCases @(
        @{ Options = @{ NsisPath = 'makensis.exe' }; ErrorText = 'NsisPath requires -CreateInstaller' }
        @{ Options = @{ NanoInstallerPath = 'nano.exe' }; ErrorText = 'NanoInstallerPath requires -CreateInstaller' }
        @{ Options = @{ Installer = 'nsis' }; ErrorText = 'Installer requires -CreateInstaller' }
        @{ Options = @{ Installer = 'nano' }; ErrorText = 'Installer requires -CreateInstaller' }
        @{ Options = @{ CreateInstaller = $true; NanoInstallerPath = 'nano.exe' }; ErrorText = 'NanoInstallerPath requires -Installer nano' }
        @{ Options = @{ CreateInstaller = $true; Installer = 'nano'; NsisPath = 'makensis.exe' }; ErrorText = 'NsisPath cannot be used with -Installer nano' }
    ) {
        param($Options, $ErrorText)
        InModuleScope AegiNext.Publish -Parameters @{ Options = $Options; ErrorText = $ErrorText } {
            Mock Get-AegiNextHost { [pscustomobject]@{ Platform = 'Windows'; Architecture = 'X64' } }
            Mock Get-AegiNextNsisCompiler { throw 'Unexpected NSIS probe.' }
            Mock Get-AegiNextNanoInstallerCompiler { throw 'Unexpected Nano Installer probe.' }
            { Invoke-AegiNextPublish -RepositoryRoot '.' @Options } | Should -Throw "*$ErrorText*"
            Should -Invoke Get-AegiNextNsisCompiler -Times 0 -Exactly
            Should -Invoke Get-AegiNextNanoInstallerCompiler -Times 0 -Exactly
        }
    }

    It 'fails <Tool> preflight before building or writing a publish directory' -TestCases @(
        @{ Tool = 'NSIS'; Choice = 'nsis' }
        @{ Tool = 'Nano Installer'; Choice = 'nano' }
    ) {
        param($Tool, $Choice)
        InModuleScope AegiNext.Publish -Parameters @{ Fixture = $TestDrive; Tool = $Tool; Choice = $Choice } {
            Mock Get-AegiNextHost { [pscustomobject]@{ Platform = 'Windows'; Architecture = 'X64' } }
            Mock Get-AegiNextNsisCompiler { throw 'Missing NSIS compiler fixture.' }
            Mock Get-AegiNextNanoInstallerCompiler { throw 'Missing Nano Installer compiler fixture.' }
            Mock Get-AegiNextEnvironment { throw 'Must not inspect the build environment.' }
            Mock Invoke-AegiNextBuild { throw 'Must not build.' }
            $output = Join-Path $Fixture 'no partial publish'
            { Invoke-AegiNextPublish -RepositoryRoot '.' -CreateInstaller -Installer $Choice -OutputDirectory $output } |
                Should -Throw "*Missing $Tool compiler*"
            Test-Path -LiteralPath $output | Should -BeFalse
            Should -Invoke Get-AegiNextEnvironment -Times 0 -Exactly
            Should -Invoke Invoke-AegiNextBuild -Times 0 -Exactly
        }
    }

    It 'rejects an incompatible DSL before inspecting the build environment or creating output' {
        InModuleScope AegiNext.Publish -Parameters @{ Fixture = $TestDrive; Repository = $repository } {
            param($Fixture, $Repository)
            Mock Get-AegiNextHost { [pscustomobject]@{ Platform = 'Windows'; Architecture = 'X64' } }
            Mock Get-AegiNextNanoInstallerCompiler { [pscustomobject]@{ Path = 'same version.exe'; Version = '1.0.0' } }
            Mock Invoke-AegiNextPublishCommand { throw 'Unsupported UninstallActions section.' }
            Mock Get-AegiNextEnvironment { throw 'Must not inspect the build environment.' }
            Mock Invoke-AegiNextBuild { throw 'Must not build.' }
            $project = Join-Path $Repository 'scripts/publish/AegiNext.nsiw'
            $output = Join-Path $Fixture 'no partial publish'
            { Invoke-AegiNextPublish -RepositoryRoot $Repository -CreateInstaller -Installer nano -OutputDirectory $output } |
                Should -Throw '*Unsupported UninstallActions*'
            Should -Invoke Invoke-AegiNextPublishCommand -Times 1 -Exactly -ParameterFilter {
                $FilePath -eq 'same version.exe' -and $WorkingDirectory -eq $Repository -and
                $Arguments.Count -eq 3 -and $Arguments[0] -eq 'validate' -and
                $Arguments[1] -eq $project -and $Arguments[2] -eq '--syntax-only'
            }
            Should -Invoke Get-AegiNextEnvironment -Times 0 -Exactly
            Should -Invoke Invoke-AegiNextBuild -Times 0 -Exactly
            Test-Path -LiteralPath $output | Should -BeFalse
        }
    }
}

Describe 'NSIS compiler discovery' {
    It 'reports a missing compiler on PATH and in standard installation directories' {
        InModuleScope AegiNext.Publish {
            Mock Find-AegiNextCommand { $null }
            Mock Test-Path { $false }
            { Get-AegiNextNsisCompiler -RepositoryRoot '.' } | Should -Throw '*Missing NSIS compiler*'
        }
    }

    It 'propagates a failed compiler version query' {
        InModuleScope AegiNext.Publish -Parameters @{ Fixture = $TestDrive } {
            param($Fixture)
            $compiler = Join-Path $Fixture 'broken compiler.exe'
            Set-Content -LiteralPath $compiler -Value 'fixture'
            Mock Invoke-AegiNextCommand { [pscustomobject]@{ ExitCode = 5; Output = 'Fixture failure' } }
            { Get-AegiNextNsisCompiler -RepositoryRoot '.' -NsisPath $compiler } | Should -Throw '*version query failed*'
        }
    }

    It 'validates an explicit compiler path containing spaces' {
        InModuleScope AegiNext.Publish -Parameters @{ Fixture = $TestDrive } {
            param($Fixture)
            $compiler = Join-Path $Fixture 'NSIS tools/makensis.exe'
            [IO.Directory]::CreateDirectory((Split-Path $compiler)) | Out-Null
            Set-Content -LiteralPath $compiler -Value 'compiler fixture'
            Mock Find-AegiNextCommand { throw 'Explicit paths must not fall back to PATH.' }
            Mock Invoke-AegiNextCommand { [pscustomobject]@{ ExitCode = 0; Output = 'v3.13' } }
            $result = Get-AegiNextNsisCompiler -RepositoryRoot $Fixture -NsisPath $compiler
            $result.Path | Should -Be $compiler
            $result.Version | Should -Be '3.13'
            Should -Invoke Invoke-AegiNextCommand -Times 1 -Exactly -ParameterFilter {
                $FilePath -eq $compiler -and $Arguments.Count -eq 1 -and $Arguments[0] -eq '/VERSION'
            }
        }
    }

    It 'rejects a missing explicit compiler without falling back' {
        InModuleScope AegiNext.Publish -Parameters @{ Fixture = $TestDrive } {
            param($Fixture)
            Mock Find-AegiNextCommand { throw 'Must not fall back.' }
            $missing = Join-Path $Fixture 'missing.exe'
            { Get-AegiNextNsisCompiler -RepositoryRoot '.' -NsisPath $missing } | Should -Throw '*Missing NSIS compiler*'
        }
    }

    It 'rejects unsupported or unrecognizable version <Version>' -TestCases @(
        @{ Version = 'v2.51' }
        @{ Version = 'v3.10' }
        @{ Version = 'unexpected output' }
    ) {
        param($Version)
        InModuleScope AegiNext.Publish -Parameters @{ Fixture = $TestDrive; Version = $Version } {
            param($Fixture, $Version)
            $compiler = Join-Path $Fixture 'old-makensis.exe'
            Set-Content -LiteralPath $compiler -Value 'compiler fixture'
            $script:nsisVersionFixture = $Version
            Mock Invoke-AegiNextCommand { [pscustomobject]@{ ExitCode = 0; Output = $script:nsisVersionFixture } }
            { Get-AegiNextNsisCompiler -RepositoryRoot $Fixture -NsisPath $compiler } | Should -Throw '*Requires NSIS 3.11 or newer*'
        }
    }
}

Describe 'NSIS package compilation' {
    It 'requires the repository license before starting the NSIS compiler' {
        InModuleScope AegiNext.Publish -Parameters @{ Fixture = $TestDrive; Repository = $repository } {
            param($Fixture, $Repository)
            $license = Join-Path $Repository 'LICENSE'
            $options = @{
                RepositoryRoot = $Repository; PayloadDirectory = $Fixture; PublishDirectory = $Fixture
                ProductVersion = '0.1.0'; FileVersion = '0.1.0.271'; RuntimeIdentifier = 'win-x64'; NsisCompiler = 'fixture'
            }
            Mock Test-Path { $false } -ParameterFilter { $LiteralPath -eq $license }
            Mock Invoke-AegiNextPublishCommand { throw 'Compiler must not be invoked.' }
            { New-AegiNextWindowsInstaller @options } | Should -Throw '*Missing Windows installer asset*LICENSE'
            Should -Invoke Invoke-AegiNextPublishCommand -Times 0 -Exactly
        }
    }

    It 'compiles explicit file ownership lists and cleans staging (<Outcome>)' -TestCases @(
        @{ Outcome = 'Success' }
        @{ Outcome = 'CompilerFailure' }
        @{ Outcome = 'MissingOutput' }
        @{ Outcome = 'EmptyOutput' }
    ) {
        param($Outcome)
        InModuleScope AegiNext.Publish -Parameters @{ Fixture = $TestDrive; Repository = $repository; Outcome = $Outcome } {
            param($Fixture, $Repository, $Outcome)
            $publish = Join-Path $Fixture "publish with spaces $Outcome"
            $payload = Join-Path $publish 'AegiNext'
            [IO.Directory]::CreateDirectory((Join-Path $payload 'tools/nested')) | Out-Null
            foreach ($name in @('aegi-next.exe', 'aegn-exporter.exe', 'aegnc.exe', 'aegn-mcp.exe', 'tools/nested/dollar$sign.txt', "tools/nested/quote's.txt"))
            {
                Set-Content -LiteralPath (Join-Path $payload $name) -Value 'published fixture'
            }
            Set-Content -LiteralPath (Join-Path $publish 'package-manifest.json') -Value 'must not be installed'
            $script:installerStaging = $null
            $script:installerIncludes = $null
            Mock Invoke-AegiNextPublishCommand {
                param($FilePath, $Arguments)
                $FilePath | Should -Be 'fixture-makensis'
                $Arguments | Should -Contain '/WX'
                $Arguments | Should -Contain '/INPUTCHARSET'
                $Arguments | Should -Contain 'UTF8'
                $configPath = ($Arguments | Where-Object { $_.StartsWith('/DAEGINEXT_CONFIG_FILE=') }).Substring('/DAEGINEXT_CONFIG_FILE='.Length)
                $script:installerStaging = Split-Path $configPath
                $config = Get-Content -LiteralPath $configPath -Raw
                $config | Should -Match 'AEGINEXT_PRODUCT_VERSION "0.1.0-beta.0"'
                $config | Should -Match 'AEGINEXT_FILE_VERSION "0.1.0.271"'
                $config | Should -Match ([regex]::Escape('!define AEGINEXT_LICENSE_FILE "' + (Join-Path $Repository 'LICENSE') + '"'))
                $includePath = Join-Path $script:installerStaging 'payload.nsh'
                $script:installerIncludes = Get-Content -LiteralPath $includePath -Raw
                if ($Outcome -eq 'CompilerFailure') { throw 'Fixture compiler failure.' }
                if ($Outcome -ne 'MissingOutput')
                {
                    $outputPath = Join-Path $script:installerStaging 'AegiNext-0.1.0-beta.0-win-x64-setup.exe'
                    [IO.File]::WriteAllBytes($outputPath, $(if ($Outcome -eq 'EmptyOutput') { [byte[]]@() } else { [Text.Encoding]::UTF8.GetBytes('installer fixture') }))
                }
                return 'compiled fixture'
            }
            $arguments = @{ RepositoryRoot = $Repository; PayloadDirectory = $payload; PublishDirectory = $publish; ProductVersion = '0.1.0-beta.0'; FileVersion = '0.1.0.271'; RuntimeIdentifier = 'win-x64'; NsisCompiler = 'fixture-makensis' }
            $invoke = { New-AegiNextWindowsInstaller @arguments }
            $installer = Join-Path $publish 'AegiNext-0.1.0-beta.0-win-x64-setup.exe'
            if ($Outcome -eq 'Success')
            {
                & $invoke | Should -Be $installer
                Test-Path -LiteralPath $installer | Should -BeTrue
            }
            else
            {
                $invoke | Should -Throw
                Test-Path -LiteralPath $installer | Should -BeFalse
            }
            Test-Path -LiteralPath $script:installerStaging | Should -BeFalse
            $script:installerIncludes | Should -Match 'Delete "\$INSTDIR\\tools\\nested\\dollar\$\$sign.txt"'
            $script:installerIncludes | Should -Match 'AegiNextCheckFile "\$INSTDIR\\aegn-exporter.exe"'
            $script:installerIncludes | Should -Match 'AegiNextCheckFile "\$INSTDIR\\aegnc.exe"'
            $script:installerIncludes | Should -Match 'AegiNextCheckFile "\$INSTDIR\\aegn-mcp.exe"'
            $script:installerIncludes | Should -Not -Match 'package-manifest.json|RMDir /r'
            $script:installerIncludes.IndexOf('RMDir "$INSTDIR\tools\nested"') | Should -BeLessThan $script:installerIncludes.IndexOf('RMDir "$INSTDIR\tools"')
        }
    }

    It 'rejects control characters in generated NSIS strings' {
        InModuleScope AegiNext.Publish {
            { ConvertTo-AegiNextNsisLiteral "file`nSection injected" } | Should -Throw '*control characters*'
            ConvertTo-AegiNextNsisLiteral 'dollar$sign"quote' | Should -Be 'dollar$$sign$\"quote'
            ConvertTo-AegiNextNsisLiteral 'dollar$sign.txt' -CompileTime | Should -Be 'dollar$sign.txt'
            { ConvertTo-AegiNextNsisLiteral '${AEGINEXT_INJECTED}' -CompileTime } | Should -Throw '*preprocessor references*'
        }
    }
}

Describe 'Nano Installer compiler discovery' {
    It 'reports a missing compiler on PATH without searching standard installation directories' {
        InModuleScope AegiNext.Publish {
            Mock Find-AegiNextCommand { $null }
            Mock Test-Path { $false }
            { Get-AegiNextNanoInstallerCompiler -RepositoryRoot '.' } | Should -Throw '*Missing Nano Installer compiler*'
        }
    }

    It 'honors an explicit compiler path during optional dependency checks' {
        InModuleScope AegiNext.Publish -Parameters @{ Fixture = $TestDrive } {
            param($Fixture)
            Mock Find-AegiNextCommand { throw 'Must not fall back.' }
            $missing = Join-Path $Fixture 'missing.exe'
            { Get-AegiNextNanoInstallerCompiler -RepositoryRoot '.' -NanoInstallerPath $missing -AllowMissing } |
                Should -Throw '*Missing Nano Installer compiler*'
        }
    }

    It 'discovers a compatible CLI through PATH without downloading a tool' {
        InModuleScope AegiNext.Publish -Parameters @{ Fixture = $TestDrive } {
            param($Fixture)
            $script:nanoPath = Join-Path $Fixture 'on-path.exe'
            Set-Content -LiteralPath $script:nanoPath -Value 'fixture'
            Mock Find-AegiNextCommand { $script:nanoPath } -ParameterFilter { $Name -eq 'nano-installer' }
            Mock Invoke-AegiNextCommand { [pscustomobject]@{ ExitCode = 0; Output = '{"version":"1.0.1","protocol":2,"layoutVersions":[1,2],"templateReady":true}' } }
            (Get-AegiNextNanoInstallerCompiler -RepositoryRoot $Fixture).Path | Should -Be $script:nanoPath
            Should -Invoke Find-AegiNextCommand -Times 1 -Exactly
        }
    }

    It 'propagates a failed compiler version query' {
        InModuleScope AegiNext.Publish -Parameters @{ Fixture = $TestDrive } {
            param($Fixture)
            $compiler = Join-Path $Fixture 'broken compiler.exe'
            Set-Content -LiteralPath $compiler -Value 'fixture'
            Mock Invoke-AegiNextCommand { [pscustomobject]@{ ExitCode = 5; Output = 'Fixture failure' } }
            { Get-AegiNextNanoInstallerCompiler -RepositoryRoot '.' -NanoInstallerPath $compiler } | Should -Throw '*version query failed*'
        }
    }

    It 'validates an explicit compiler path containing spaces' {
        InModuleScope AegiNext.Publish -Parameters @{ Fixture = $TestDrive } {
            param($Fixture)
            $compiler = Join-Path $Fixture 'Nano Installer tools/nano-installer.exe'
            [IO.Directory]::CreateDirectory((Split-Path $compiler)) | Out-Null
            Set-Content -LiteralPath $compiler -Value 'compiler fixture'
            Mock Find-AegiNextCommand { throw 'Explicit paths must not fall back to PATH.' }
            Mock Invoke-AegiNextCommand { [pscustomobject]@{ ExitCode = 0; Output = '{"version":"1.1.0-beta.3","protocol":2,"layoutVersions":[1,2],"templateReady":true}' } }
            $result = Get-AegiNextNanoInstallerCompiler -RepositoryRoot $Fixture -NanoInstallerPath $compiler
            $result.Path | Should -Be $compiler
            $result.Version | Should -Be '1.1.0-beta.3'
            Should -Invoke Invoke-AegiNextCommand -Times 1 -Exactly -ParameterFilter {
                $FilePath -eq $compiler -and $Arguments.Count -eq 2 -and $Arguments[0] -eq '--version' -and $Arguments[1] -eq '--json'
            }
        }
    }

    It 'rejects a missing explicit compiler without falling back' {
        InModuleScope AegiNext.Publish -Parameters @{ Fixture = $TestDrive } {
            param($Fixture)
            Mock Find-AegiNextCommand { throw 'Must not fall back.' }
            $missing = Join-Path $Fixture 'missing.exe'
            { Get-AegiNextNanoInstallerCompiler -RepositoryRoot '.' -NanoInstallerPath $missing } | Should -Throw '*Missing Nano Installer compiler*'
        }
    }

    It 'rejects unsupported or incomplete CLI metadata <Version>' -TestCases @(
        @{ Version = '{"version":"1.0.0","protocol":1,"templateReady":true}' }
        @{ Version = '{"version":"2.0.0","protocol":2,"layoutVersions":[1,2],"templateReady":true}' }
        @{ Version = '{"version":"0.9.9","protocol":2,"layoutVersions":[1,2],"templateReady":true}' }
        @{ Version = '{"version":"1.0.0","protocol":2,"templateReady":true}' }
        @{ Version = '{"version":"1.0.0","protocol":2,"layoutVersions":[1],"templateReady":true}' }
        @{ Version = '{"version":"1.0.0","protocol":2,"layoutVersions":["2"],"templateReady":true}' }
        @{ Version = '{"version":"1.0.0","protocol":2,"layoutVersions":[1,2],"templateReady":false}' }
        @{ Version = '{"version":"1.0.0","protocol":2,"layoutVersions":[1,2],"templateReady":"true"}' }
        @{ Version = '{"version":"1.0.0","protocol":"2","layoutVersions":[1,2],"templateReady":true}' }
        @{ Version = '{"version":"1.0.0","protocol":2,"layoutVersions":[1,2]}' }
        @{ Version = 'unexpected output' }
    ) {
        param($Version)
        InModuleScope AegiNext.Publish -Parameters @{ Fixture = $TestDrive; Version = $Version } {
            param($Fixture, $Version)
            $compiler = Join-Path $Fixture 'old-nano-installer.exe'
            Set-Content -LiteralPath $compiler -Value 'compiler fixture'
            $script:nanoVersionFixture = $Version
            Mock Invoke-AegiNextCommand { [pscustomobject]@{ ExitCode = 0; Output = $script:nanoVersionFixture } }
            { Get-AegiNextNanoInstallerCompiler -RepositoryRoot $Fixture -NanoInstallerPath $compiler } | Should -Throw '*Requires Nano Installer 1.x*'
        }
    }
}

Describe 'Nano Installer package compilation' {
    It 'rejects an out-of-range Windows file version <FileVersion> before invoking the compiler' -TestCases @(
        @{ FileVersion = '65535.1.0.271' }
        @{ FileVersion = '0.65535.0.271' }
        @{ FileVersion = '0.1.65535.271' }
        @{ FileVersion = '0.1.0.65535' }
    ) {
        param($FileVersion)
        InModuleScope AegiNext.Publish -Parameters @{ Fixture = $TestDrive; Repository = $repository; FileVersion = $FileVersion } {
            param($Fixture, $Repository, $FileVersion)
            $payload = Join-Path $Fixture "invalid version payload $FileVersion"
            [IO.Directory]::CreateDirectory($payload) | Out-Null
            foreach ($name in @('aegi-next.exe', 'aegn-exporter.exe', 'aegnc.exe', 'aegn-mcp.exe'))
            {
                Set-Content -LiteralPath (Join-Path $payload $name) -Value 'fixture'
            }
            $installerArguments = @{
                RepositoryRoot = $Repository; PayloadDirectory = $payload; PublishDirectory = $Fixture
                ProductVersion = '0.1.0'; FileVersion = $FileVersion; RuntimeIdentifier = 'win-x64'; NanoInstallerCompiler = 'fixture'; Tag = 'rel/stable/0.1.0.1'
            }
            Mock Invoke-AegiNextPublishCommand { throw 'Compiler must not be invoked.' }
            { New-AegiNextWindowsInstaller @installerArguments -WhatIf } |
                Should -Throw '*Invalid Windows file version*'
            Should -Invoke Invoke-AegiNextPublishCommand -Times 0 -Exactly
        }
    }

    It 'requires the CLI executable before invoking the installer compiler' {
        InModuleScope AegiNext.Publish -Parameters @{ Fixture = $TestDrive; Repository = $repository } {
            param($Fixture, $Repository)
            $payload = Join-Path $Fixture 'missing CLI payload'
            [IO.Directory]::CreateDirectory($payload) | Out-Null
            foreach ($name in @('aegi-next.exe', 'aegn-exporter.exe'))
            {
                Set-Content -LiteralPath (Join-Path $payload $name) -Value 'fixture'
            }
            Mock Invoke-AegiNextPublishCommand { throw 'Compiler must not be invoked.' }
            $arguments = @{ RepositoryRoot = $Repository; PayloadDirectory = $payload; PublishDirectory = $Fixture; ProductVersion = '0.1.0'; FileVersion = '0.1.0.271'; RuntimeIdentifier = 'win-x64'; NanoInstallerCompiler = 'fixture'; Tag = 'rel/stable/0.1.0.1' }
            { New-AegiNextWindowsInstaller @arguments } |
                Should -Throw '*aegnc.exe*'
            Should -Invoke Invoke-AegiNextPublishCommand -Times 0 -Exactly
        }
    }

    It 'supplies separate build arguments, verifies the installer and cleans staging (<Outcome>)' -TestCases @(
        @{ Outcome = 'Success' }
        @{ Outcome = 'Signed' }
        @{ Outcome = 'EmptySignature' }
        @{ Outcome = 'MissingSignature' }
        @{ Outcome = 'CompilerFailure' }
        @{ Outcome = 'VerificationFailure' }
        @{ Outcome = 'MissingOutput' }
        @{ Outcome = 'EmptyOutput' }
    ) {
        param($Outcome)
        InModuleScope AegiNext.Publish -Parameters @{ Fixture = $TestDrive; Repository = $repository; Outcome = $Outcome } {
            param($Fixture, $Repository, $Outcome)
            $publish = Join-Path $Fixture "publish with spaces $Outcome"
            $payload = Join-Path $publish 'AegiNext'
            [IO.Directory]::CreateDirectory((Join-Path $payload 'tools/nested')) | Out-Null
            foreach ($name in @('aegi-next.exe', 'aegn-exporter.exe', 'aegnc.exe', 'aegn-mcp.exe', 'tools/nested/dollar$sign.txt', "tools/nested/quote's.txt"))
            {
                Set-Content -LiteralPath (Join-Path $payload $name) -Value 'published fixture'
            }
            Set-Content -LiteralPath (Join-Path $publish 'package-manifest.json') -Value 'must not be installed'
            $script:installerStaging = $null
            $script:outcome = $Outcome
            $script:expectedTemplate = Join-Path $Repository 'scripts/publish/AegiNext.nsiw'
            $script:payloadPath = (Resolve-Path -LiteralPath $payload).ProviderPath
            $script:fileName = 'AegiNext-0.1.0-beta.0-win-x64-setup.exe'
            Mock Invoke-AegiNextPublishCommand {
                param($FilePath, $Arguments)
                $FilePath | Should -Be 'fixture-nano-installer'
                if ($Arguments[0] -eq 'verify')
                {
                    $Arguments.Count | Should -Be 2
                    $Arguments[1] | Should -Be (Join-Path $script:installerStaging $script:fileName)
                    if ($script:outcome -eq 'VerificationFailure') { throw 'Verification failed.' }
                    return 'verified'
                }
                $script:installerStaging = $Arguments[-1]
                $Arguments | Should -Be @('build', $script:expectedTemplate, '--define', "Payload=$script:payloadPath",
                    '--define', 'ProductVersion=0.1.0-beta.0', '--define', 'FileVersion=0.1.0.271',
                    '--define', 'Tag=rel/beta/0.1.0.0', '--output', $script:installerStaging)
                $target = Join-Path $script:installerStaging $script:fileName
                if ($script:outcome -eq 'CompilerFailure') { throw 'Compiler failed.' }
                if ($script:outcome -ne 'MissingOutput')
                {
                    $bytes = if ($script:outcome -eq 'EmptyOutput') { [byte]0 } else { [byte]1 }
                    [IO.File]::WriteAllBytes($target, [byte[]]::new($bytes))
                    if ($script:outcome -in @('Signed', 'EmptySignature'))
                    {
                        $signature = if ($script:outcome -eq 'Signed') { 'signed metadata' } else { '' }
                        [IO.File]::WriteAllText("$target.sig.json", $signature)
                    }
                }
                return 'compiled'
            }
            $arguments = @{
                RepositoryRoot = $Repository; PayloadDirectory = $payload; PublishDirectory = $publish
                ProductVersion = '0.1.0-beta.0'; FileVersion = '0.1.0.271'; Tag = 'rel/beta/0.1.0.0'
                RuntimeIdentifier = 'win-x64'; NanoInstallerCompiler = 'fixture-nano-installer'
            }
            $invoke = { New-AegiNextWindowsInstaller @arguments }
            $installer = Join-Path $publish $script:fileName
            $script:signKey = $env:NANO_SIGN_KEY
            $env:NANO_SIGN_KEY = if ($Outcome -in @('Signed', 'MissingSignature')) { 'fixture.pem' } else { $null }
            try
            {
                if ($Outcome -in @('Success', 'Signed'))
                {
                    & $invoke | Should -Be $installer
                    Test-Path -LiteralPath $installer | Should -BeTrue
                    if ($Outcome -eq 'Signed')
                    {
                        Get-Content -LiteralPath "$installer.sig.json" -Raw | Should -BeExactly 'signed metadata'
                    }
                    Should -Invoke Invoke-AegiNextPublishCommand -Times 1 -Exactly -ParameterFilter { $Arguments[0] -eq 'verify' }
                    { New-AegiNextWindowsInstaller @arguments } | Should -Throw '*already exists*'
                }
                else
                {
                    $invoke | Should -Throw
                    Test-Path -LiteralPath $installer | Should -BeFalse
                    Test-Path -LiteralPath "$installer.sig.json" | Should -BeFalse
                }
            }
            finally
            {
                $env:NANO_SIGN_KEY = $script:signKey
            }
            $script:installerStaging | Should -Not -BeNullOrEmpty
            Test-Path -LiteralPath $script:installerStaging | Should -BeFalse
        }
    }

    It 'rejects payload files reserved for installer metadata' {
        InModuleScope AegiNext.Publish -Parameters @{ Fixture = $TestDrive; Repository = $repository } {
            param($Fixture, $Repository)
            $payload = Join-Path $Fixture 'reserved payload'
            [IO.Directory]::CreateDirectory($payload) | Out-Null
            foreach ($name in @('aegi-next.exe', 'aegn-exporter.exe', 'aegnc.exe', 'aegn-mcp.exe', 'install-state.ini'))
            {
                Set-Content -LiteralPath (Join-Path $payload $name) -Value 'fixture'
            }
            $arguments = @{ RepositoryRoot = $Repository; PayloadDirectory = $payload; PublishDirectory = $Fixture; ProductVersion = '0.1.0'; FileVersion = '0.1.0.271'; RuntimeIdentifier = 'win-x64'; NanoInstallerCompiler = 'fixture'; Tag = 'rel/stable/0.1.0.1' }
            { New-AegiNextWindowsInstaller @arguments } | Should -Throw '*Reserved installer path*'
        }
    }

    It 'preserves existing identity, shortcuts and all four entry points in the checked-in project' {
        $scriptText = Get-Content -LiteralPath (Join-Path $repository 'scripts/publish/AegiNext.nsiw') -Raw
        foreach ($line in @('Id=AegiNext', 'Legacy=NSIS', 'RegistryId=AegiNext', 'DesktopShortcut=false', 'StartMenuShortcut=true',
            'Name=AegiNEXT', 'Required=aegi-next.exe,aegn-exporter.exe,aegnc.exe,aegn-mcp.exe', 'Supported=en-US,zh-CN,ja-JP'))
        {
            ($scriptText -split '\r?\n') -ccontains $line | Should -BeTrue
        }
    }

    It 'offers localized, opt-in cleanup limited to the AegiNext profile' {
        $source = Get-Content -LiteralPath (Join-Path $repository 'scripts/publish/AegiNext.nsiw') -Raw
        $sections = $source -split '(?m)(?=^\[)'
        $uninstall = $sections | Where-Object { $_.StartsWith('[Uninstall]') }
        foreach ($locale in @('', '.zh-CN', '.ja-JP'))
        {
            $uninstall | Should -Match ('(?m)^CleanupText' + [regex]::Escape($locale) + '=\S')
        }
        $actions = @($sections | Where-Object { $_.StartsWith('[UninstallActions.') })
        $actions.Count | Should -Be 1
        $lines = $actions[0] -split '\r?\n'
        foreach ($line in @('Type=RemoveDirectory', 'Root=ProductAppData', 'Target=.', 'Condition=Uninstall.Cleanup'))
        {
            $lines -ccontains $line | Should -BeTrue
        }
    }
}
