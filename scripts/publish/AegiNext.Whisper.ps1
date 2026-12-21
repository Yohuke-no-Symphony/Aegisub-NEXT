#Requires -Version 7.2

$script:AegiNextWhisperVersion = '1.9.6'
. (Join-Path $PSScriptRoot 'AegiNext.WhisperEncoders.ps1')

function Get-AegiNextWhisperAccelerator
{
    param([string] $RuntimeIdentifier)
    switch ($RuntimeIdentifier)
    {
        'osx-arm64' { [pscustomobject]@{ Backend = 'metal'; RelativePath = 'tools/whisper-cli-metal' } }
        'win-x64' { [pscustomobject]@{ Backend = 'vulkan'; RelativePath = 'tools/whisper-cli-vulkan.exe' } }
    }
}

function Get-AegiNextWhisperArchive
{
    param([string] $Cache, [string] $Name, [string] $Uri, [string] $Sha256)
    [IO.Directory]::CreateDirectory($cache) | Out-Null
    $archive = Join-Path $cache "$Sha256-$Name.tar.gz"
    if (!(Test-Path -LiteralPath $archive -PathType Leaf) -or (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $Sha256)
    {
        $partial = "$archive.$([guid]::NewGuid().ToString('N')).partial"
        try
        {
            Write-Information -InformationAction Continue -MessageData "[whisper] Downloading the locked $Name source..."
            Invoke-WebRequest -Uri $Uri -OutFile $partial -MaximumRetryCount 2 -RetryIntervalSec 2 -ErrorAction Stop
            if ((Get-FileHash -LiteralPath $partial -Algorithm SHA256).Hash -ne $Sha256)
            {
                throw "Unexpected SHA-256 for $Name."
            }
            [IO.File]::Move($partial, $archive, $true)
        }
        finally
        {
            [IO.File]::Delete($partial)
        }
    }
    return $archive
}

function Get-AegiNextWhisperSource
{
    param([string] $RepositoryRoot)
    $version = $script:AegiNextWhisperVersion
    Get-AegiNextWhisperArchive (Join-Path $RepositoryRoot '.dependencies/downloads') "whisper.cpp-$version" `
        "https://codeload.github.com/ggml-org/whisper.cpp/tar.gz/refs/tags/v$version" `
        '7AB15DC88022D2425AD94DCFFD8ABBF1B6D7018089B4E48D6B40780738E0B445'
}

function Get-AegiNextWhisperSpirvSource
{
    param([string] $RepositoryRoot)
    $tag = 'vulkan-sdk-1.4.350.0'
    Get-AegiNextWhisperArchive (Join-Path $RepositoryRoot '.dependencies/downloads') "SPIRV-Headers-$tag" `
        "https://codeload.github.com/KhronosGroup/SPIRV-Headers/tar.gz/refs/tags/$tag" `
        '9905D9341F20388ADB852C77DD982F2C4D539FD68E6C1F1BCEBF034715F2D1D5'
}

function Get-AegiNextWhisperWindowsCompilerArgument
{
    @('-G', 'Visual Studio 17 2022', '-A', 'x64', '-T', 'v143,host=x64')
}

function Get-AegiNextWhisperVulkanSdk
{
    param([string] $RepositoryRoot, [object] $HostInfo = (Get-AegiNextHost), [switch] $AllowMissing)
    $projectRoot = Get-AegiNextProjectSdkRoot $RepositoryRoot $HostInfo 'whisper-vulkan'
    $version = Split-Path -Path $projectRoot -Leaf
    $patch = ($version -split '\.')[2]
    $candidates = @($env:VULKAN_SDK, $projectRoot)
    if ($env:SystemDrive)
    {
        $candidates += Join-Path "$($env:SystemDrive)/" "VulkanSDK/$version"
    }
    foreach ($candidate in $candidates | Where-Object { $_ -and [IO.Path]::IsPathFullyQualified($_) } | Select-Object -Unique)
    {
        $header = Join-Path $candidate 'Include/vulkan/vulkan_core.h'
        if ((Test-Path -LiteralPath $header -PathType Leaf) -and
            (Test-Path -LiteralPath (Join-Path $candidate 'Lib/vulkan-1.lib') -PathType Leaf) -and
            (Test-Path -LiteralPath (Join-Path $candidate 'Bin/glslc.exe') -PathType Leaf) -and
            ((Get-Content -LiteralPath $header -Raw) -match "(?m)^#define\s+VK_HEADER_VERSION\s+$patch\r?$"))
        {
            if ($candidate -eq $projectRoot)
            {
                try
                {
                    Assert-AegiNextSdkReceipt $projectRoot $RepositoryRoot $HostInfo 'whisper-vulkan'
                }
                catch
                {
                    if ($AllowMissing) { continue }
                    throw
                }
            }
            return (Resolve-Path -LiteralPath $candidate).ProviderPath
        }
    }
    if (!$AllowMissing)
    {
        throw "Whisper Vulkan requires Visual Studio 2022 x64 C++ Build Tools and the LunarG x64 Vulkan SDK $version. Run install-dependency.ps1 or set VULKAN_SDK to a compatible SDK."
    }
}

function Add-AegiNextWhisperRuntime
{
    param(
        [Parameter(Mandatory)][string] $RepositoryRoot,
        [Parameter(Mandatory)][string] $Payload,
        [Parameter(Mandatory)][ValidateSet('osx-arm64', 'osx-x64', 'win-x64')][string] $RuntimeIdentifier,
        [Parameter(Mandatory)][hashtable] $NativePrefixes,
        [ValidateRange(1, 128)][int] $Jobs = 2,
        [switch] $Development
    )
    $version = $script:AegiNextWhisperVersion
    $tool = if ($RuntimeIdentifier -eq 'win-x64') { 'whisper-cli.exe' } else { 'whisper-cli' }
    $relativePath = "tools/$tool"
    $destination = Join-Path $Payload $relativePath
    $license = Join-Path $Payload 'LICENSE-whisper.cpp.txt'
    $accelerator = Get-AegiNextWhisperAccelerator $RuntimeIdentifier
    $runtime = [pscustomobject]@{ RelativePath = $relativePath; Version = $version; Accelerator = $accelerator; Encoders = @() }
    if ($Development -and [IO.File]::Exists($destination) -and [IO.File]::Exists($license))
    {
        try
        {
            Test-AegiNextWhisperRuntime -Payload $Payload -RelativePath $relativePath -Version $version
            if ($accelerator)
            {
                Test-AegiNextWhisperRuntime -Payload $Payload -RelativePath $accelerator.RelativePath -Version $version
            }
            return $runtime
        }
        catch
        {
            Write-Verbose "Rebuilding the Whisper runtime: $_"
        }
    }

    $vulkanSdk = if ($accelerator -and $RuntimeIdentifier -eq 'win-x64') { Get-AegiNextWhisperVulkanSdk $RepositoryRoot }
    $archive = Get-AegiNextWhisperSource $RepositoryRoot

    $work = [IO.Directory]::CreateTempSubdirectory('aeginext-whisper-')
    try
    {
        $tar = Find-AegiNextCommand 'tar'
        if (!$tar) { throw 'tar is required to extract the locked whisper.cpp source.' }
        $null = Invoke-AegiNextWhisperCommand $tar @('-xf', $archive, '-C', $work.FullName) $work.FullName
        $source = Join-Path $work.FullName "whisper.cpp-$version"
        $cmake = $NativePrefixes['cmake']
        $base = @('-S', $source, '-DBUILD_SHARED_LIBS=OFF', '-DWHISPER_BUILD_IS_DEV=OFF',
            '-DWHISPER_BUILD_TESTS=OFF', '-DWHISPER_BUILD_EXAMPLES=ON', '-DWHISPER_BUILD_SERVER=OFF',
            '-DGGML_NATIVE=OFF', '-DGGML_OPENMP=OFF', '-DGGML_CCACHE=OFF', '-DGGML_AVX=OFF',
            '-DGGML_AVX2=OFF', '-DGGML_BMI2=OFF', '-DGGML_FMA=OFF', '-DGGML_F16C=OFF', '-DGGML_SSE42=OFF')
        $native = @('-G', 'Ninja', '-DCMAKE_BUILD_TYPE=Release',
            "-DCMAKE_C_COMPILER=$($NativePrefixes['cc'])", "-DCMAKE_CXX_COMPILER=$($NativePrefixes['cxx'])",
            "-DCMAKE_MAKE_PROGRAM=$($NativePrefixes['ninja'])")
        if ($RuntimeIdentifier -eq 'win-x64')
        {
            $native += '-DCMAKE_EXE_LINKER_FLAGS=-static'
            if ([Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq [Runtime.InteropServices.Architecture]::Arm64)
            {
                $native += @('-DCMAKE_SYSTEM_NAME=Windows', '-DCMAKE_SYSTEM_PROCESSOR=AMD64')
            }
        }
        else
        {
            $architecture = if ($RuntimeIdentifier -eq 'osx-arm64') { 'arm64' } else { 'x86_64' }
            $native += @('-DCMAKE_OSX_DEPLOYMENT_TARGET=14.0', "-DCMAKE_OSX_ARCHITECTURES=$architecture")
        }

        $build = Join-Path $work.FullName 'build-cpu'
        Write-Information -InformationAction Continue -MessageData "[whisper] Building the whisper.cpp $version CPU companion..."
        $null = Invoke-AegiNextWhisperCommand $cmake ($base + $native + @('-B', $build, '-DGGML_METAL=OFF', '-DGGML_VULKAN=OFF')) $work.FullName -StreamOutput
        $null = Invoke-AegiNextWhisperCommand $cmake @('--build', $build, '--target', 'whisper-cli', '--parallel', "$Jobs") $work.FullName -StreamOutput
        Test-AegiNextWhisperRuntime -Payload $build -RelativePath "bin/$tool" -Version $version

        [IO.Directory]::CreateDirectory((Split-Path -LiteralPath $destination)) | Out-Null
        $stagedExecutable = "$destination.$([guid]::NewGuid().ToString('N')).partial"
        try
        {
            Copy-Item -LiteralPath (Join-Path $build "bin/$tool") -Destination $stagedExecutable -ErrorAction Stop
            Copy-Item -LiteralPath (Join-Path $source 'LICENSE') -Destination $license -Force -ErrorAction Stop
            [IO.File]::Move($stagedExecutable, $destination, $true)
        }
        finally
        {
            [IO.File]::Delete($stagedExecutable)
        }
        if ($accelerator)
        {
            $gpuBuild = Join-Path $work.FullName 'build-gpu'
            if ($vulkanSdk)
            {
                $spirvTag = 'vulkan-sdk-1.4.350.0'
                $spirvArchive = Get-AegiNextWhisperSpirvSource $RepositoryRoot
                $null = Invoke-AegiNextWhisperCommand $tar @('-xf', $spirvArchive, '-C', $work.FullName) $work.FullName
                $spirvSource = Join-Path $work.FullName "SPIRV-Headers-$spirvTag"
                $spirvBuild = Join-Path $work.FullName 'build-spirv-headers'
                $spirvPrefix = Join-Path $work.FullName 'spirv-headers'
                $vs = Get-AegiNextWhisperWindowsCompilerArgument
                $null = Invoke-AegiNextWhisperCommand $cmake ($vs + @('-S', $spirvSource, '-B', $spirvBuild,
                    "-DCMAKE_INSTALL_PREFIX=$spirvPrefix", '-DSPIRV_HEADERS_ENABLE_TESTS=OFF', '-DSPIRV_HEADERS_ENABLE_INSTALL=ON')) $work.FullName -StreamOutput
                $null = Invoke-AegiNextWhisperCommand $cmake @('--install', $spirvBuild, '--config', 'Release') $work.FullName -StreamOutput
                # Keep the shader generator's MSBuild tracking files below MAX_PATH.
                $shaderLayout = Join-Path $work.FullName 'shader-layout.cmake'
                Set-Content -LiteralPath $shaderLayout -Value 'set_property(DIRECTORY PROPERTY EP_PREFIX "${CMAKE_CURRENT_LIST_DIR}/vk")'
                $gpu = $vs + @('-DGGML_METAL=OFF', '-DGGML_VULKAN=ON', '-DCMAKE_POLICY_DEFAULT_CMP0091=NEW',
                    '-DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded', '-DCMAKE_EXE_LINKER_FLAGS=/DELAYLOAD:vulkan-1.dll delayimp.lib',
                    "-DCMAKE_PROJECT_ggml_INCLUDE:FILEPATH=$shaderLayout",
                    "-DVulkan_INCLUDE_DIR=$(Join-Path $vulkanSdk 'Include')", "-DVulkan_LIBRARY=$(Join-Path $vulkanSdk 'Lib/vulkan-1.lib')",
                    "-DVulkan_GLSLC_EXECUTABLE=$(Join-Path $vulkanSdk 'Bin/glslc.exe')",
                    "-DSPIRV-Headers_DIR=$(Join-Path $spirvPrefix 'share/cmake/SPIRV-Headers')")
                $gpuOutput = 'bin/Release/whisper-cli.exe'
                Copy-Item -LiteralPath (Join-Path $spirvSource 'LICENSE') -Destination (Join-Path $Payload 'LICENSE-SPIRV-Headers.txt') -ErrorAction Stop
            }
            else
            {
                $gpu = $native + @('-DGGML_METAL=ON', '-DGGML_METAL_EMBED_LIBRARY=ON', '-DGGML_VULKAN=OFF')
                $gpuOutput = 'bin/whisper-cli'
            }
            Write-Information -InformationAction Continue -MessageData "[whisper] Building the whisper.cpp $version $($accelerator.Backend) companion..."
            $null = Invoke-AegiNextWhisperCommand $cmake ($base + $gpu + @('-B', $gpuBuild)) $work.FullName -StreamOutput
            $null = Invoke-AegiNextWhisperCommand $cmake @('--build', $gpuBuild, '--config', 'Release', '--target', 'whisper-cli', '--parallel', "$Jobs") $work.FullName -StreamOutput
            Copy-Item -LiteralPath (Join-Path $gpuBuild $gpuOutput) -Destination (Join-Path $Payload $accelerator.RelativePath) -ErrorAction Stop
            Test-AegiNextWhisperRuntime -Payload $Payload -RelativePath $accelerator.RelativePath -Version $version
            if (!$Development)
            {
                $runtime.Encoders = @(Add-AegiNextWhisperEncoders -RepositoryRoot $RepositoryRoot -Payload $Payload -RuntimeIdentifier $RuntimeIdentifier `
                    -Cmake $cmake -BaseArguments $base -NativeArguments $native -Source $source -WorkDirectory $work.FullName -Jobs $Jobs)
            }
        }
        return $runtime
    }
    finally
    {
        $work.Delete($true)
    }
}

function Invoke-AegiNextWhisperCommand
{
    param([string] $FilePath, [string[]] $Arguments, [string] $WorkingDirectory, [switch] $StreamOutput)
    $result = Invoke-AegiNextCommand -FilePath $FilePath -Arguments $Arguments -WorkingDirectory $WorkingDirectory -StreamOutput:$StreamOutput
    if ($result.ExitCode -ne 0)
    {
        throw "$FilePath failed ($($result.ExitCode)): $($result.Output)"
    }

    return $result.Output
}

function Test-AegiNextWhisperRuntime
{
    param(
        [Parameter(Mandatory)][string] $Payload,
        [Parameter(Mandatory)][string] $RelativePath,
        [Parameter(Mandatory)][string] $Version
    )
    $identity = Invoke-AegiNextWhisperCommand (Join-Path $Payload $RelativePath) @('--version') $Payload
    if ($identity.Trim() -cne "whisper.cpp version: $Version")
    {
        throw "Unexpected version for the packaged Whisper runtime: $identity"
    }
}
