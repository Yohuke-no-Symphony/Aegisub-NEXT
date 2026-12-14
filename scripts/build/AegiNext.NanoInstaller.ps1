#Requires -Version 7.2

function Get-AegiNextNanoInstallerCompiler
{
    param([Parameter(Mandatory)][string] $RepositoryRoot, [string] $NanoInstallerPath, [switch] $AllowMissing)
    $candidate = if ($NanoInstallerPath) { $NanoInstallerPath } else { Find-AegiNextCommand 'nano-installer' }
    $message = 'Missing Nano Installer compiler. Install Nano Installer 1.x with layout 2 and protocol 2 Windows x64 templates, add nano-installer to PATH or supply -NanoInstallerPath.'
    if ($candidate -and (Test-Path -LiteralPath $candidate -PathType Leaf))
    {
        $compiler = (Resolve-Path -LiteralPath $candidate).ProviderPath
        $result = Invoke-AegiNextCommand $compiler @('--version', '--json') $RepositoryRoot
        if ($result.ExitCode -ne 0)
        {
            $message = "Nano Installer version query failed at $compiler (exit $($result.ExitCode)). $($result.Output)"
        }
        else
        {
            $message = "Requires Nano Installer 1.x with layout 2, protocol 2 and Windows x64 templates. Invalid --version --json response from $compiler."
            try
            {
                $metadata = ConvertFrom-Json -InputObject $result.Output -AsHashtable -ErrorAction Stop
                if ($metadata -is [Collections.IDictionary] -and $metadata['version'] -is [string] -and $metadata['version'] -cmatch '^1\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-beta\.(0|[1-9][0-9]*))?\z' -and
                    $metadata['layoutVersions'] -is [array] -and
                    @($metadata['layoutVersions'] | Where-Object { $_ -is [long] -and $_ -eq 2 }).Count -eq 1 -and
                    $metadata['protocol'] -is [long] -and $metadata['protocol'] -eq 2 -and $metadata['templateReady'] -is [bool] -and $metadata['templateReady'])
                {
                    return [pscustomobject]@{ Path = $compiler; Version = $metadata['version']; Protocol = $metadata['protocol'] }
                }
            }
            catch
            {
                $message += " $($_.Exception.Message)"
            }
        }
    }
    if (!$AllowMissing -or $NanoInstallerPath)
    {
        throw $message
    }
    Write-Warning $message
}
