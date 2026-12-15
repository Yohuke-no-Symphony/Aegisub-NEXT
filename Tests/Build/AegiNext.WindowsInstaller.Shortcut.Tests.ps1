#Requires -Version 7.2
#Requires -Modules @{ ModuleName = 'Pester'; RequiredVersion = '5.7.1' }

BeforeDiscovery {
    $ready = $IsWindows -and [bool](Get-Command nano-installer -CommandType Application -ErrorAction SilentlyContinue)
    $admin = $false
    if ($ready)
    {
        $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
        try
        {
            $principal = [Security.Principal.WindowsPrincipal]::new($identity)
            $admin = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
        }
        finally { $identity.Dispose() }
    }
    $legacy = $ready -and [bool](Get-Command makensis -CommandType Application -ErrorAction SilentlyContinue)
    $installScope = if ($admin) { 'AllUsers' } else { 'CurrentUser' }
}

Describe 'AegiNext Nano Installer project' {
    It 'uses the product artwork and repository agreement, with two opt-in tasks' {
        $repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
        $source = Get-Content -LiteralPath (Join-Path $repository 'scripts/publish/AegiNext.nsiw') -Raw
        $lines = $source -split '\r?\n'
        foreach ($line in @('Icon=build:path:../../src/AegiNext.Desktop/Assets/AppIcon.ico',
            'Logo=build:path:../../src/AegiNext.Desktop/Assets/AppIcon-256.png',
            'License=build:path:../../LICENSE', 'LicenseFile=${License}', 'Type=LicenseViewer',
            'Extension=.aeginext', 'Condition=Task.AssociateProject', 'Condition=Task.AddToPath'))
        {
            $lines -ccontains $line | Should -BeTrue
        }
        foreach ($name in @('AddToPath', 'AssociateProject'))
        {
            $section = ($source -split '(?m)(?=^\[)') | Where-Object { $_.StartsWith("[Tasks.$name]") }
            $section | Should -Match '(?m)^Selected=false\r?$'
            $section | Should -Match '(?m)^Name\.zh-CN=\S'
            $section | Should -Match '(?m)^Name\.ja-JP=\S'
        }
        Get-Content -LiteralPath (Join-Path $repository 'LICENSE') -Raw | Should -Match 'GNU GENERAL PUBLIC LICENSE\s+Version 3,'
    }
}

Describe 'Native Nano Installer lifecycle for <Mode>' -Tag InstallerIntegration -Skip:(!$ready) -ForEach @(
    @{ Mode = $installScope }
) {
    BeforeAll {
        $repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
        Import-Module (Join-Path $repository 'scripts/publish/AegiNext.Publish.psm1') -Force
        $publishModule = Get-Module AegiNext.Publish
        $fixture = Join-Path $TestDrive 'shortcut fixture'
        $project = Join-Path $fixture 'scripts/publish'
        $assets = Join-Path $fixture 'src/AegiNext.Desktop/Assets'
        $payload = Join-Path $fixture 'payload'
        $output = Join-Path $fixture 'package'
        $id = 'AegiNext-Test-' + [guid]::NewGuid().ToString('N')
        $registryKey = "Software\Microsoft\Windows\CurrentVersion\Uninstall\$id"
        foreach ($directory in @($project, $assets, $payload, $output))
        {
            [IO.Directory]::CreateDirectory($directory) | Out-Null
        }
        $source = Get-Content -LiteralPath (Join-Path $repository 'scripts/publish/AegiNext.nsiw') -Raw
        Copy-Item -LiteralPath (Join-Path $repository 'LICENSE') -Destination $fixture
        $source = $source.Replace('Extension=.aeginext', "Extension=.$id")
        $source = $source.Replace('Id=AegiNext', "Id=$id").Replace('Name=AegiNEXT', "Name=$id")
        $source = $source.Replace('Name=AegiNext/', "Name=$id/").Replace('DirectoryName=AegiNext', "DirectoryName=$id")
        if ($source -cnotmatch "(?m)^Id=$id\s*$" -or $source -cnotmatch "(?m)^RegistryId=$id\s*$" -or
            $source -cnotmatch "(?m)^DirectoryName=$id\s*$" -or $source -cmatch '(?m)^Name=AegiNext/|^Name=AegiNEXT\s*$')
        {
            throw 'Test product identity or shortcuts are not isolated.'
        }
        [IO.File]::WriteAllText((Join-Path $project 'AegiNext.nsiw'), $source, [Text.UTF8Encoding]::new($false))
        foreach ($name in @('AppIcon.ico', 'AppIcon-256.png'))
        {
            Copy-Item -LiteralPath (Join-Path $repository "src/AegiNext.Desktop/Assets/$name") -Destination $assets
        }
        foreach ($name in @('aegi-next.exe', 'aegn-exporter.exe', 'aegnc.exe', 'aegn-mcp.exe'))
        {
            Set-Content -LiteralPath (Join-Path $payload $name) -Value 'packaged test fixture'
        }
        $installer = & $publishModule {
            param($Root, $Payload, $Output)
            $compiler = Get-AegiNextNanoInstallerCompiler -RepositoryRoot $Root
            $null = Invoke-AegiNextPublishCommand $compiler.Path @('validate', (Join-Path $Root 'scripts/publish/AegiNext.nsiw'), '--syntax-only') $Root
            New-AegiNextWindowsInstaller -RepositoryRoot $Root -PayloadDirectory $Payload -PublishDirectory $Output `
                -ProductVersion 0.1.0 -FileVersion 0.1.0.271 -Tag rel/stable/0.1.0.1 -RuntimeIdentifier win-x64 -NanoInstallerCompiler $compiler.Path
        } $fixture $payload $output

        function Invoke-InstallerFixture
        {
            param([string] $FilePath, [string] $Arguments)
            $process = Start-Process -FilePath $FilePath -ArgumentList $Arguments -Wait -PassThru
            try { return $process.ExitCode }
            finally { $process.Dispose() }
        }

        function New-LegacyFixture
        {
            $text = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Fixtures/AegiNext.Legacy.nsi') -Raw
            $text = $text.Replace('Software\Microsoft\Windows\CurrentVersion\Uninstall\AegiNext', $registryKey)
            $text = $text.Replace('$SMPROGRAMS\AegiNext', ('$SMPROGRAMS\' + $id))
            $text = $text.Replace('$DESKTOP\AegiNEXT.lnk', ('$DESKTOP\' + $id + '.lnk'))
            $text = $text.Replace('MULTIUSER_INSTALLMODE_INSTDIR "AegiNext"', ('MULTIUSER_INSTALLMODE_INSTDIR "' + $id + '"'))
            $text = $text.Replace('MULTIUSER_EXECUTIONLEVEL Highest', 'MULTIUSER_EXECUTIONLEVEL User')
            $legacyProject = Join-Path $fixture 'legacy.nsi'
            $legacyExe = Join-Path $fixture 'legacy.exe'
            $legacyConfig = Join-Path $fixture 'legacy.nsh'
            $legacyFiles = Join-Path $fixture 'files.nsh'
            [IO.File]::WriteAllText($legacyProject, $text)
            @(
                '!define AEGINEXT_PRODUCT_VERSION "0.0.1"'
                '!define AEGINEXT_FILE_VERSION "0.0.1.1"'
                '!define AEGINEXT_ESTIMATED_SIZE 1'
                '!define AEGINEXT_ICON_FILE "' + (Join-Path $assets 'AppIcon.ico') + '"'
                '!define AEGINEXT_OUTPUT_FILE "' + $legacyExe + '"'
                '!define AEGINEXT_PAYLOAD_INCLUDE "' + $legacyFiles + '"'
            ) | Set-Content -LiteralPath $legacyConfig -Encoding utf8NoBOM
            @(
                '!macro AegiNextCheckInstalledFiles'
                '!macroend'
                '!macro AegiNextInstallFiles'
                'File "' + (Join-Path $payload 'aegi-next.exe') + '"'
                '!macroend'
                '!macro AegiNextUninstallFiles'
                'Delete "$INSTDIR\aegi-next.exe"'
                '!macroend'
            ) | Set-Content -LiteralPath $legacyFiles -Encoding utf8NoBOM
            & makensis /NOCD /V2 /INPUTCHARSET UTF8 "/DAEGINEXT_CONFIG_FILE=$legacyConfig" $legacyProject | Out-Host
            if ($LASTEXITCODE -ne 0) { throw 'Legacy migration fixture failed to compile.' }
            return $legacyExe
        }
    }

    BeforeEach {
        $machine = $Mode -eq 'AllUsers'
        $installation = if ($machine) { Join-Path $env:ProgramFiles $id } else { Join-Path $fixture "installed with spaces $id" }
        $desktop = if ($machine) { 'CommonDesktopDirectory' } else { 'DesktopDirectory' }
        $programs = if ($machine) { 'CommonPrograms' } else { 'Programs' }
        $shortcut = Join-Path ([Environment]::GetFolderPath($desktop)) "$id.lnk"
        $menu = Join-Path ([Environment]::GetFolderPath($programs)) $id
        $hive = if ($machine) { [Microsoft.Win32.RegistryHive]::LocalMachine } else { [Microsoft.Win32.RegistryHive]::CurrentUser }
        $root = [Microsoft.Win32.RegistryKey]::OpenBaseKey($hive, [Microsoft.Win32.RegistryView]::Registry64)
        $environmentKey = if ($machine) { 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment' } else { 'Environment' }
        $handler = "Software\Classes\$id.Project"
        $extension = "Software\Classes\.$id"
        $uninstaller = Join-Path $installation 'Uninstall.exe'
        $receipt = Join-Path $installation '.nano-install.json'
        $profileFixture = New-Item -Path (Join-Path ([Environment]::GetFolderPath('ApplicationData')) $id) -ItemType Directory -ErrorAction Stop
        $preferences = Join-Path $profileFixture.FullName 'preferences.json'
        Set-Content -LiteralPath $preferences -Value 'personal data' -NoNewline
    }

    AfterEach {
        try
        {
            if ((Test-Path -LiteralPath $uninstaller) -and (Test-Path -LiteralPath $receipt))
            {
                $null = Invoke-InstallerFixture $uninstaller "/S /$Mode _?=$installation"
            }
            $root.DeleteSubKeyTree($registryKey, $false)
            $root.DeleteSubKeyTree($handler, $false)
            $root.DeleteSubKeyTree($extension, $false)
            $environment = $root.OpenSubKey($environmentKey, $true)
            if ($environment)
            {
                try
                {
                    $raw = $environment.GetValue('Path', $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
                    if ($raw -and ($raw -split ';') -contains $installation)
                    {
                        $remaining = @($raw -split ';' | Where-Object { $_ -ne $installation })
                        if ($remaining.Count) { $environment.SetValue('Path', ($remaining -join ';'), $environment.GetValueKind('Path')) }
                        else { $environment.DeleteValue('Path') }
                    }
                }
                finally { $environment.Dispose() }
            }
            foreach ($path in @($shortcut, $menu, $installation))
            {
                if ($path.Contains($id) -and (Test-Path -LiteralPath $path))
                {
                    Remove-Item -LiteralPath $path -Recurse -Force
                }
            }
        }
        finally
        {
            $root.Dispose()
            if ($profileFixture -and $profileFixture.Name -ceq $id -and [IO.Directory]::Exists($profileFixture.FullName))
            {
                [IO.File]::Delete($preferences)
                $profileFixture.Delete()
            }
        }
    }

    It 'retains PATH and Open with choices on upgrade and removes them when disabled or uninstalled' {
        foreach ($switches in @('/AddToPath /Task=AssociateProject', ''))
        {
            Invoke-InstallerFixture $installer "/S /$Mode $switches /D=$installation" | Should -Be 0
            $environment = $root.OpenSubKey($environmentKey)
            try { @($environment.GetValue('Path') -split ';' | Where-Object { $_ -eq $installation }).Count | Should -Be 1 }
            finally { $environment.Dispose() }
            $candidates = $root.OpenSubKey("$extension\OpenWithProgids")
            try { $candidates.GetValueNames() | Should -Contain "$id.Project" }
            finally { $candidates.Dispose() }
            $command = $root.OpenSubKey("$handler\shell\open\command")
            try { $command.GetValue('') | Should -BeExactly ('"' + (Join-Path $installation 'aegi-next.exe') + '" "%1"') }
            finally { $command.Dispose() }
        }
        Invoke-InstallerFixture $installer "/S /$Mode /NoAddToPath /NoTask=AssociateProject /D=$installation" | Should -Be 0
        $root.OpenSubKey($handler) | Should -BeNullOrEmpty
        $root.OpenSubKey($extension) | Should -BeNullOrEmpty
        $environment = $root.OpenSubKey($environmentKey)
        try { ($environment.GetValue('Path') -split ';') | Should -Not -Contain $installation }
        finally { $environment.Dispose() }
        Invoke-InstallerFixture $installer "/S /$Mode /AddToPath /Task=AssociateProject /D=$installation" | Should -Be 0
        Invoke-InstallerFixture $uninstaller "/S /$Mode _?=$installation" | Should -Be 0
        $root.OpenSubKey($handler) | Should -BeNullOrEmpty
        $root.OpenSubKey($extension) | Should -BeNullOrEmpty
        $environment = $root.OpenSubKey($environmentKey)
        try { ($environment.GetValue('Path') -split ';') | Should -Not -Contain $installation }
        finally { $environment.Dispose() }
    }

    It 'handles optional desktop shortcuts, enabled=<Enabled>' -ForEach @(
        @{ Enabled = $false }
        @{ Enabled = $true }
    ) {
        $option = if ($Enabled) { ' /DesktopShortcut' } else { '' }
        Invoke-InstallerFixture $installer "/S /$Mode$option /D=$installation" | Should -Be 0
        Test-Path -LiteralPath $shortcut | Should -Be $Enabled
        $state = Get-Content -LiteralPath $receipt -Raw | ConvertFrom-Json
        $state.Id | Should -BeExactly $id
        $state.Options.AllUsers | Should -Be $machine
        $state.Options.DesktopShortcut | Should -Be $Enabled
        $state.UninstallActions.Count | Should -Be 1
        $state.UninstallActions[0].Values.Root | Should -BeExactly 'ProductAppData'
        $state.UninstallActions[0].Values.Target | Should -BeExactly '.'
        $key = $root.OpenSubKey($registryKey)
        try { $key.GetValue('InstallLocation') | Should -Be $installation }
        finally { $key.Dispose() }
        if ($Enabled)
        {
            $shell = New-Object -ComObject WScript.Shell
            try
            {
                $link = $shell.CreateShortcut($shortcut)
                try
                {
                    $link.TargetPath | Should -Be (Join-Path $installation 'aegi-next.exe')
                    $link.WorkingDirectory | Should -Be $installation
                    ($link.IconLocation -split ',\s*0$')[0].Trim('"') | Should -Be (Join-Path $installation 'aegi-next.exe')
                }
                finally { [Runtime.InteropServices.Marshal]::FinalReleaseComObject($link) | Out-Null }
            }
            finally { [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) | Out-Null }
        }
        Invoke-InstallerFixture $uninstaller "/S /$Mode _?=$installation" | Should -Be 0
        Get-Content -LiteralPath $preferences -Raw | Should -BeExactly 'personal data'
        Test-Path -LiteralPath $shortcut | Should -BeFalse
        Test-Path -LiteralPath $menu | Should -BeFalse
        Test-Path -LiteralPath $receipt | Should -BeFalse
        foreach ($name in @('aegi-next.exe', 'aegn-exporter.exe', 'aegnc.exe', 'aegn-mcp.exe'))
        {
            Test-Path -LiteralPath (Join-Path $installation $name) | Should -BeFalse
        }
    }

    It 'preserves an existing desktop shortcut when it is not selected' {
        Set-Content -LiteralPath $shortcut -Value 'unowned desktop shortcut'
        Invoke-InstallerFixture $installer "/S /$Mode /D=$installation" | Should -Be 0
        Invoke-InstallerFixture $uninstaller "/S /$Mode _?=$installation" | Should -Be 0
        Get-Content -LiteralPath $shortcut -Raw | Should -Match 'unowned desktop shortcut'
    }

    It 'refuses to take over an unowned desktop shortcut' {
        Set-Content -LiteralPath $shortcut -Value 'unowned shortcut'
        Invoke-InstallerFixture $installer "/S /$Mode /DesktopShortcut /D=$installation" | Should -Not -Be 0
        Test-Path -LiteralPath $receipt | Should -BeFalse
        Get-Content -LiteralPath $shortcut -Raw | Should -Match 'unowned shortcut'
    }

    It 'migrates the existing per-user NSIS install and preserves user files' -Skip:(!$legacy -or $admin) {
        $old = New-LegacyFixture
        Invoke-InstallerFixture $old "/S /CurrentUser /DesktopShortcut /D=$installation" | Should -Be 0
        Set-Content -LiteralPath (Join-Path $installation 'personal.txt') -Value 'unowned data'
        Invoke-InstallerFixture $installer '/S /CurrentUser' | Should -Be 0
        Get-Content -LiteralPath $preferences -Raw | Should -BeExactly 'personal data'
        Test-Path -LiteralPath $shortcut | Should -BeTrue
        Test-Path -LiteralPath (Join-Path $installation 'install-state.ini') | Should -BeFalse
        Test-Path -LiteralPath $receipt | Should -BeTrue
        Invoke-InstallerFixture $uninstaller "/S /CurrentUser _?=$installation" | Should -Be 0
        Get-Content -LiteralPath $preferences -Raw | Should -BeExactly 'personal data'
        Get-Content -LiteralPath (Join-Path $installation 'personal.txt') -Raw | Should -Match 'unowned data'
    }
}
