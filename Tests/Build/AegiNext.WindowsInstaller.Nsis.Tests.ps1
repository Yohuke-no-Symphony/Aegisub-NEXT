#Requires -Version 7.2
#Requires -Modules @{ ModuleName = 'Pester'; RequiredVersion = '5.7.1' }

using namespace Microsoft.Win32

BeforeDiscovery {
    $ready = $IsWindows -and [Environment]::Is64BitOperatingSystem -and
        [bool](Get-Command makensis -CommandType Application -ErrorAction SilentlyContinue)
}

Describe 'NSIS installation wizard' {
    BeforeAll {
        $lines = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../../scripts/publish/AegiNext.WindowsInstaller.nsi')
    }

    It 'includes the PATH helper with a Windows directory separator' {
        $lines | Should -Contain '!include "${__FILEDIR__}\AegiNext.EnvironmentPath.nsh"'
    }

    It 'requires license acceptance after welcome and leaves both shell options unchecked' {
        $previous = -1
        foreach ($directive in @('!insertmacro MUI_PAGE_WELCOME', '!define MUI_LICENSEPAGE_CHECKBOX',
            '!insertmacro MUI_PAGE_LICENSE "${AEGINEXT_LICENSE_FILE}"', '!insertmacro MUI_PAGE_COMPONENTS', '!insertmacro MUI_PAGE_INSTFILES'))
        {
            $index = [Array]::IndexOf($lines, $directive)
            $index | Should -BeGreaterThan $previous -Because $directive
            $previous = $index
        }
        $lines | Should -Contain '!define PROJECT_EXTENSION ".aeginext"'
        $lines | Should -Contain 'Section /o "$(AddToPathOption)" SEC_PATH'
        $lines | Should -Contain 'Section /o "$(AssociateProjectOption)" SEC_PROJECT'
    }
}

Describe 'NSIS current-user shell integration' -Tag InstallerIntegration -Skip:(!$ready) {
    BeforeAll {
        $repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
        Import-Module (Join-Path $repository 'scripts/publish/AegiNext.Publish.psm1') -Force
        $project = Join-Path $TestDrive 'scripts/publish'
        $assets = Join-Path $TestDrive 'src/AegiNext.Desktop/Assets'
        $payload = Join-Path $TestDrive 'fixture payload'
        foreach ($directory in @($project, $assets, $payload))
        {
            [IO.Directory]::CreateDirectory($directory) | Out-Null
        }
        Copy-Item -LiteralPath (Join-Path $repository 'LICENSE') -Destination $TestDrive
        Copy-Item -LiteralPath (Join-Path $repository 'src/AegiNext.Desktop/Assets/AppIcon.ico') -Destination $assets
        foreach ($name in @('aegi-next.exe', 'aegn-exporter.exe', 'aegnc.exe', 'aegn-mcp.exe'))
        {
            Set-Content -LiteralPath (Join-Path $payload $name) -Value 'test fixture'
        }

        $id = 'AegiNext-Test-' + [guid]::NewGuid().ToString('N')
        $registry = "Software\$id"
        $extension = "HKEY_CURRENT_USER\$registry\Classes\.$id"
        $handler = "HKEY_CURRENT_USER\$registry\Classes\$id.Project"
        $redirect = @{
            'Software\Microsoft\Windows\CurrentVersion\Uninstall\AegiNext' = "$registry\Uninstall"
            'Software\Classes' = "$registry\Classes"
            '!define PROJECT_PROGID "AegiNext.Project"' = '!define PROJECT_PROGID "' + $id + '.Project"'
            '!define PROJECT_EXTENSION ".aeginext"' = '!define PROJECT_EXTENSION ".' + $id + '"'
            '!define USER_ENVIRONMENT_KEY "Environment"' = '!define USER_ENVIRONMENT_KEY "' + $registry + '\Environment"'
            'SYSTEM\CurrentControlSet\Control\Session Manager\Environment' = "$registry\MachineEnvironment"
            '$SMPROGRAMS\AegiNext' = '$INSTDIR\StartMenu'
            '$DESKTOP\AegiNEXT.lnk' = '$INSTDIR\Desktop.lnk'
            'MULTIUSER_INSTALLMODE_INSTDIR "AegiNext"' = 'MULTIUSER_INSTALLMODE_INSTDIR "' + $id + '"'
            'MULTIUSER_EXECUTIONLEVEL Highest' = "MULTIUSER_EXECUTIONLEVEL User`r`n!define MULTIUSER_EXECUTIONLEVEL_ALLUSERS"
        }
        $replaced = @{}
        $files = Get-ChildItem -Path (Join-Path $repository 'scripts/publish/*') -File -Include 'AegiNext.WindowsInstaller.nsi', 'AegiNext.*.nsh'
        foreach ($file in $files)
        {
            $source = [IO.File]::ReadAllText($file.FullName)
            foreach ($literal in $redirect.Keys)
            {
                if (!$source.Contains($literal)) { continue }
                $source = $source.Replace($literal, $redirect[$literal])
                $replaced[$literal] = $true
            }
            [IO.File]::WriteAllText((Join-Path $project $file.Name), $source)
        }
        foreach ($literal in $redirect.Keys)
        {
            if (!$replaced[$literal]) { throw "NSIS fixture could not isolate: $literal" }
        }
        $installer = & (Get-Module AegiNext.Publish) {
            param($Root, $Payload)
            $compiler = Get-AegiNextNsisCompiler -RepositoryRoot $Root
            New-AegiNextWindowsInstaller -RepositoryRoot $Root -PayloadDirectory $Payload -PublishDirectory $Root `
                -ProductVersion 0.1.0 -FileVersion 0.1.0.271 -RuntimeIdentifier win-x64 -NsisCompiler $compiler.Path
        } $TestDrive $payload

        function Invoke-NsisFixture
        {
            param([string] $Options, [switch] $Uninstall, [int] $ExpectedExitCode = 0)
            $file = if ($Uninstall) { Join-Path $installation 'Uninstall.exe' } else { $installer }
            $arguments = if ($Uninstall) { "/S /CurrentUser _?=$installation" } else { "/S /CurrentUser $Options /D=$installation" }
            $process = Start-Process -FilePath $file -ArgumentList $arguments -PassThru
            try
            {
                if (!$process.WaitForExit(30000))
                {
                    $process.Kill($true)
                    $process.WaitForExit()
                    throw 'NSIS timed out.'
                }
                $process.ExitCode | Should -Be $ExpectedExitCode
            }
            finally { $process.Dispose() }
        }

        function Assert-Integration
        {
            param([bool] $Enabled)
            $expected = if ($Enabled) { "$original;$installation" } else { $original }
            $environment.GetValue('Path', $null, 'DoNotExpandEnvironmentNames') | Should -BeExactly $expected
            $environment.GetValueKind('Path') | Should -Be 'ExpandString'
            [Registry]::GetValue($extension, '', $null) | Should -BeExactly 'Other.Editor'
            [Registry]::GetValue("$extension\OpenWithProgids", 'Other.Editor', $null) | Should -BeExactly 'keep'
            $candidate = [Registry]::GetValue("$extension\OpenWithProgids", "$id.Project", $null)
            ($null -ne $candidate) | Should -Be $Enabled
            (Test-Path -LiteralPath "Registry::$handler") | Should -Be $Enabled
            if ($Enabled)
            {
                [Registry]::GetValue("$handler\DefaultIcon", '', $null) | Should -BeExactly ('"' + $installation + '\aegi-next.exe",0')
                [Registry]::GetValue("$handler\shell\open\command", '', $null) | Should -BeExactly ('"' + $installation + '\aegi-next.exe" "%1"')
            }
        }
    }

    BeforeEach {
        $installation = Join-Path $TestDrive ('installed with spaces ' + [guid]::NewGuid().ToString('N'))
        $environment = [Registry]::CurrentUser.CreateSubKey("$registry\Environment")
        [Registry]::SetValue($extension, '', 'Other.Editor')
        [Registry]::SetValue("$extension\OpenWithProgids", 'Other.Editor', 'keep')
    }

    AfterEach {
        try { $environment.Dispose() }
        finally { [Registry]::CurrentUser.DeleteSubKeyTree($registry, $false) }
    }

    It 'keeps opt-in choices through upgrades and restores a long unexpanded PATH on disable and uninstall' {
        $original = ('%SystemRoot%\System32;' * 180) + 'C:\Existing Tools'
        $environment.SetValue('Path', $original, 'ExpandString')
        Invoke-NsisFixture
        Assert-Integration $false
        Invoke-NsisFixture '/AddToPath /Task=AssociateProject'
        Assert-Integration $true
        Invoke-NsisFixture
        Assert-Integration $true
        Invoke-NsisFixture '/NoAddToPath /NoTask=AssociateProject'
        Assert-Integration $false
        Invoke-NsisFixture '/AddToPath /Task=AssociateProject'
        Assert-Integration $true
        Invoke-NsisFixture -Uninstall
        Assert-Integration $false
        Test-Path -LiteralPath (Join-Path $installation 'aegi-next.exe') | Should -BeFalse
    }

    It 'never owns an existing PATH entry or changes its registry type' {
        $existing = 'C:\Tools;"' + $installation.ToUpperInvariant().Replace('\', '/') + '/";D:\Other'
        $environment.SetValue('Path', $existing, 'String')
        Invoke-NsisFixture '/AddToPath'
        $environment.GetValue('Path') | Should -BeExactly $existing
        Invoke-NsisFixture -Uninstall
        $environment.GetValue('Path') | Should -BeExactly $existing
        $environment.GetValueKind('Path') | Should -Be 'String'
    }

    It 'preserves entries added by another program after installation' {
        Invoke-NsisFixture '/AddToPath'
        $environment.GetValue('Path') | Should -BeExactly $installation
        $environment.SetValue('Path', "$installation;C:\Later", 'ExpandString')
        Invoke-NsisFixture -Uninstall
        $environment.GetValue('Path') | Should -BeExactly 'C:\Later'
    }

    It 'leaves an incompatible registration untouched before writing any shell integration' {
        [Registry]::SetValue("$extension\OpenWithProgids", "$id.Project", 7, 'DWord')
        Invoke-NsisFixture '/AddToPath /Task=AssociateProject' -ExpectedExitCode 1
        [Registry]::GetValue("$extension\OpenWithProgids", "$id.Project", $null) | Should -Be 7
        Test-Path -LiteralPath "Registry::$handler" | Should -BeFalse
        $environment.GetValue('Path') | Should -BeNullOrEmpty
    }

    It 'clears stale ownership and preserves a command changed after setup' {
        [IO.Directory]::CreateDirectory($installation) | Out-Null
        Set-Content -LiteralPath (Join-Path $installation 'install-state.ini') -Encoding ascii -Value @(
            '[Install]', 'Mode=CurrentUser', 'AddToPath=1', 'PathOwnership=Created'
        )
        $environment.SetValue('Path', $installation, 'String')
        Invoke-NsisFixture '/Task=AssociateProject'
        [Registry]::SetValue("$handler\shell\open\command", '', 'another command')
        Invoke-NsisFixture -Uninstall
        [Registry]::GetValue("$handler\shell\open\command", '', $null) | Should -BeExactly 'another command'
        $environment.GetValue('Path') | Should -BeExactly $installation
    }
}
