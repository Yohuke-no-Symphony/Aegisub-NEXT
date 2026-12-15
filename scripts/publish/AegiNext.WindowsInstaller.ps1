#Requires -Version 7.2

. (Join-Path $PSScriptRoot '../build/AegiNext.InstallerTools.ps1')
. (Join-Path $PSScriptRoot 'AegiNext.NsisInstaller.ps1')

function New-AegiNextWindowsInstaller
{
    [CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'Low')]
    param([Parameter(Mandatory)][string] $RepositoryRoot, [Parameter(Mandatory)][string] $PayloadDirectory,
        [Parameter(Mandatory)][string] $PublishDirectory, [Parameter(Mandatory)][string] $ProductVersion,
        [Parameter(Mandatory)][version] $FileVersion,
        [Parameter(Mandatory)][ValidateSet('win-x64')][string] $RuntimeIdentifier,
        [Parameter(Mandatory, ParameterSetName = 'NSIS')][string] $NsisCompiler,
        [Parameter(Mandatory, ParameterSetName = 'Nano')][string] $Tag,
        [Parameter(Mandatory, ParameterSetName = 'Nano')][string] $NanoInstallerCompiler)
    $payload = (Resolve-Path -LiteralPath $PayloadDirectory).ProviderPath
    $publish = (Resolve-Path -LiteralPath $PublishDirectory).ProviderPath
    $useNano = $PSCmdlet.ParameterSetName -eq 'Nano'
    $icon = Join-Path $RepositoryRoot 'src/AegiNext.Desktop/Assets/AppIcon.ico'
    $license = Join-Path $RepositoryRoot 'LICENSE'
    if ($useNano)
    {
        $tool = 'Nano Installer'
        $scriptPath = Join-Path $RepositoryRoot 'scripts/publish/AegiNext.nsiw'
        $logo = Join-Path $RepositoryRoot 'src/AegiNext.Desktop/Assets/AppIcon-256.png'
        $assets = @($scriptPath, $icon, $logo, $license)
    }
    else
    {
        $tool = 'NSIS'
        $scriptPath = Join-Path $RepositoryRoot 'scripts/publish/AegiNext.WindowsInstaller.nsi'
        $assets = @($scriptPath, $icon, $license, (Join-Path $RepositoryRoot 'scripts/publish/AegiNext.EnvironmentPath.nsh'))
    }
    foreach ($path in $assets)
    {
        if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing Windows installer asset: $path" }
    }
    foreach ($name in @('aegi-next.exe', 'aegn-exporter.exe', 'aegnc.exe', 'aegn-mcp.exe'))
    {
        if (!(Test-Path -LiteralPath (Join-Path $payload $name) -PathType Leaf)) { throw "Missing published Windows executable: $name" }
    }
    foreach ($name in @('Uninstall.exe', 'install-state.ini', '.nano-install.json', '.nano-transaction'))
    {
        if (Test-Path -LiteralPath (Join-Path $payload $name)) { throw "Reserved installer path in payload: $name" }
    }
    $null = ConvertTo-AegiNextProductVersion -Value $ProductVersion
    $fileVersionText = $FileVersion.ToString()
    if ($FileVersion.Revision -lt 0 -or @($fileVersionText.Split('.') | Where-Object { [int]$_ -gt 65534 }).Count) { throw "Invalid Windows file version: $FileVersion" }
    $installer = Join-Path $publish "AegiNext-$ProductVersion-$RuntimeIdentifier-setup.exe"
    if ((Test-Path -LiteralPath $installer) -or (Test-Path -LiteralPath "$installer.sig.json"))
    {
        throw "Installer destination already exists: $installer"
    }
    if (!$PSCmdlet.ShouldProcess($installer, "Build the Windows installer with $tool")) { return }
    Write-Information -InformationAction Continue -MessageData "[publish] Building the Windows installer with $tool..."
    $staging = Join-Path $publish ('.installer-stage-' + [guid]::NewGuid().ToString('N'))
    [IO.Directory]::CreateDirectory($staging) | Out-Null
    try
    {
        $compiled = Join-Path $staging ([IO.Path]::GetFileName($installer))
        if ($useNano)
        {
            $buildArguments = @('build', $scriptPath, '--define', "Payload=$payload", '--define', "ProductVersion=$ProductVersion",
                '--define', "FileVersion=$fileVersionText", '--define', "Tag=$Tag", '--output', $staging)
            $null = Invoke-AegiNextPublishCommand $NanoInstallerCompiler $buildArguments $RepositoryRoot -StreamOutput
        }
        else
        {
            Invoke-AegiNextNsisCompiler -RepositoryRoot $RepositoryRoot -Payload $payload -OutputFile $compiled `
                -ProductVersion $ProductVersion -FileVersion $fileVersionText -ScriptPath $scriptPath -Icon $icon -License $license -NsisCompiler $NsisCompiler
        }
        if (!(Test-Path -LiteralPath $compiled -PathType Leaf) -or (Get-Item -LiteralPath $compiled).Length -eq 0)
        {
            throw "$tool did not create the expected nonempty Windows installer."
        }
        $signed = $false
        if ($useNano)
        {
            $null = Invoke-AegiNextPublishCommand $NanoInstallerCompiler @('verify', $compiled) $RepositoryRoot -StreamOutput
            $signed = Test-Path -LiteralPath "$compiled.sig.json" -PathType Leaf
            if (($env:NANO_SIGN_KEY -and !$signed) -or ($signed -and (Get-Item -LiteralPath "$compiled.sig.json").Length -eq 0))
            {
                throw 'Nano Installer did not create the expected detached signature.'
            }
        }
        if ($signed) { [IO.File]::Move("$compiled.sig.json", "$installer.sig.json") }
        try
        {
            [IO.File]::Move($compiled, $installer)
        }
        catch
        {
            if ($signed) { [IO.File]::Delete("$installer.sig.json") }
            throw
        }
        return $installer
    }
    finally
    {
        if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force -Confirm:$false }
    }
}
