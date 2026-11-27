#Requires -Version 7.2

function Add-AegiNextWhisperRuntime
{
    param(
        [Parameter(Mandatory)][string] $RepositoryRoot,
        [Parameter(Mandatory)][string] $Payload,
        [Parameter(Mandatory)][ValidateSet('osx-arm64', 'osx-x64', 'win-x64')][string] $RuntimeIdentifier,
        [Parameter(Mandatory)][hashtable] $NativePrefixes,
        [ValidateRange(1, 128)][int] $Jobs = 2
    )
    $version = '1.9.6'
    $sourceSha256 = '7AB15DC88022D2425AD94DCFFD8ABBF1B6D7018089B4E48D6B40780738E0B445'
    $sourceUri = "https://codeload.github.com/ggml-org/whisper.cpp/tar.gz/refs/tags/v$version"
    $cache = Join-Path $RepositoryRoot '.dependencies/downloads'
    [IO.Directory]::CreateDirectory($cache) | Out-Null
    $archive = Join-Path $cache "$sourceSha256-whisper.cpp-$version.tar.gz"
    if (!(Test-Path -LiteralPath $archive -PathType Leaf) -or (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $sourceSha256)
    {
        $partial = "$archive.$([guid]::NewGuid().ToString('N')).partial"
        try
        {
            Write-Information -InformationAction Continue -MessageData "[publish] Downloading the locked whisper.cpp $version source..."
            Invoke-WebRequest -Uri $sourceUri -OutFile $partial -MaximumRetryCount 2 -RetryIntervalSec 2 -ErrorAction Stop
            if ((Get-FileHash -LiteralPath $partial -Algorithm SHA256).Hash -ne $sourceSha256)
            {
                throw "Unexpected SHA-256 for whisper.cpp $version."
            }
            [IO.File]::Move($partial, $archive, $true)
        }
        finally
        {
            [IO.File]::Delete($partial)
        }
    }

    $work = [IO.Directory]::CreateTempSubdirectory('aeginext-whisper-')
    try
    {
        $tar = Find-AegiNextCommand 'tar'
        if (!$tar) { throw 'tar is required to extract the locked whisper.cpp source.' }
        $null = Invoke-AegiNextPublishCommand $tar @('-xf', $archive, '-C', $work.FullName) $work.FullName
        $source = Join-Path $work.FullName "whisper.cpp-$version"
        $build = Join-Path $work.FullName 'build'
        $configure = @('-S', $source, '-B', $build, '-G', 'Ninja', '-DCMAKE_BUILD_TYPE=Release',
            "-DCMAKE_C_COMPILER=$($NativePrefixes['cc'])", "-DCMAKE_CXX_COMPILER=$($NativePrefixes['cxx'])",
            "-DCMAKE_MAKE_PROGRAM=$($NativePrefixes['ninja'])", '-DBUILD_SHARED_LIBS=OFF', '-DWHISPER_BUILD_IS_DEV=OFF',
            '-DWHISPER_BUILD_TESTS=OFF', '-DWHISPER_BUILD_EXAMPLES=ON', '-DWHISPER_BUILD_SERVER=OFF',
            '-DGGML_NATIVE=OFF', '-DGGML_METAL=OFF', '-DGGML_OPENMP=OFF', '-DGGML_CCACHE=OFF', '-DGGML_AVX=OFF',
            '-DGGML_AVX2=OFF', '-DGGML_BMI2=OFF', '-DGGML_FMA=OFF', '-DGGML_F16C=OFF', '-DGGML_SSE42=OFF')
        if ($RuntimeIdentifier -eq 'win-x64')
        {
            $configure += '-DCMAKE_EXE_LINKER_FLAGS=-static'
        }
        else
        {
            $architecture = if ($RuntimeIdentifier -eq 'osx-arm64') { 'arm64' } else { 'x86_64' }
            $configure += @('-DCMAKE_OSX_DEPLOYMENT_TARGET=14.0', "-DCMAKE_OSX_ARCHITECTURES=$architecture")
        }

        Write-Information -InformationAction Continue -MessageData "[publish] Building the whisper.cpp $version CPU companion..."
        $cmake = $NativePrefixes['cmake']
        $null = Invoke-AegiNextPublishCommand $cmake $configure $work.FullName -StreamOutput
        $null = Invoke-AegiNextPublishCommand $cmake @('--build', $build, '--target', 'whisper-cli', '--parallel', "$Jobs") $work.FullName -StreamOutput
        $tool = if ($RuntimeIdentifier -eq 'win-x64') { 'whisper-cli.exe' } else { 'whisper-cli' }
        $tools = Join-Path $Payload 'tools'
        [IO.Directory]::CreateDirectory($tools) | Out-Null
        Copy-Item -LiteralPath (Join-Path $build "bin/$tool") -Destination (Join-Path $tools $tool) -ErrorAction Stop
        Copy-Item -LiteralPath (Join-Path $source 'LICENSE') -Destination (Join-Path $Payload 'LICENSE-whisper.cpp.txt') -ErrorAction Stop
        $null = Test-AegiNextWhisperRuntime -Payload $Payload -RelativePath "tools/$tool" -Version $version
        return [pscustomobject]@{ RelativePath = "tools/$tool"; Version = $version }
    }
    finally
    {
        $work.Delete($true)
    }
}

function Test-AegiNextWhisperRuntime
{
    param(
        [Parameter(Mandatory)][string] $Payload,
        [Parameter(Mandatory)][string] $RelativePath,
        [Parameter(Mandatory)][string] $Version
    )
    $identity = Invoke-AegiNextPublishCommand (Join-Path $Payload $RelativePath) @('--version') $Payload
    if ($identity.Trim() -cne "whisper.cpp version: $Version")
    {
        throw "Unexpected version for the packaged Whisper runtime: $identity"
    }
}
