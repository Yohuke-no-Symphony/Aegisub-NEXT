#Requires -Version 7.2

function Get-AegiNextNsisCompiler
{
    param([Parameter(Mandatory)][string] $RepositoryRoot, [string] $NsisPath, [switch] $AllowMissing)
    $candidates = if ($NsisPath) { @($NsisPath) } else {
        @(
            Find-AegiNextCommand 'makensis'
            foreach ($prefix in @(${env:ProgramFiles(x86)}, $env:ProgramFiles))
            {
                if ($prefix) { Join-Path $prefix 'NSIS/makensis.exe' }
            }
            $scoop = Find-AegiNextCommand 'scoop'
            if ($scoop)
            {
                $prefix = Invoke-AegiNextCommand $scoop @('prefix', 'nsis') $RepositoryRoot
                if ($prefix.ExitCode -eq 0 -and $prefix.Output.Trim())
                {
                    Join-Path $prefix.Output.Trim() 'bin/makensis.exe'
                }
            }
        )
    }

    $errorDetail = 'Missing NSIS compiler. Install NSIS 3.11 or newer and add makensis to PATH, or supply -NsisPath with the makensis.exe path.'
    foreach ($candidate in $candidates | Where-Object { $_ } | Select-Object -Unique)
    {
        if (!(Test-Path -LiteralPath $candidate -PathType Leaf)) { continue }
        $compiler = (Resolve-Path -LiteralPath $candidate).ProviderPath
        $result = Invoke-AegiNextCommand $compiler @('/VERSION') $RepositoryRoot
        $output = $result.Output.Trim()
        if ($result.ExitCode -ne 0)
        {
            $errorDetail = "NSIS version query failed at $compiler (exit $($result.ExitCode)). $output"
        }
        elseif ($output -match '^v?(\d+\.\d+(?:\.\d+)?)$' -and [version]$Matches[1] -ge [version]'3.11')
        {
            return [pscustomobject]@{ Path = $compiler; Version = $Matches[1] }
        }
        else
        {
            $errorDetail = "Requires NSIS 3.11 or newer; found '$output' at $compiler."
        }
    }
    if (!$AllowMissing -or $NsisPath)
    {
        throw $errorDetail
    }
}
