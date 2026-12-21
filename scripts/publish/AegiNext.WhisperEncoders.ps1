#Requires -Version 7.2

function Get-AegiNextWhisperEncoder
{
    param([string] $RuntimeIdentifier)
    switch ($RuntimeIdentifier)
    {
        'osx-arm64' { [pscustomobject]@{ Backend = 'coreml'; RelativePath = 'tools/whisper-cli-coreml' } }
        'win-x64' {
            foreach ($backend in @('openvino', 'vitisai'))
            {
                [pscustomobject]@{ Backend = $backend; RelativePath = "tools/whisper-$backend/whisper-cli-$backend.exe" }
            }
        }
    }
}

function Get-AegiNextWhisperEncoderSdk
{
    param([string] $Backend)
    $root = switch ($Backend)
    {
        'openvino' { $env:AEGINEXT_WHISPER_OPENVINO_ROOT }
        'vitisai' { $env:AEGINEXT_WHISPER_FLEXMLRT_ROOT }
    }
    if (!$root) { return }
    if (![IO.Path]::IsPathFullyQualified($root) -or !(Test-Path -LiteralPath $root -PathType Container))
    {
        throw "The Whisper $Backend SDK must be an existing absolute directory: $root"
    }
    return (Resolve-Path -LiteralPath $root).ProviderPath
}

function Get-AegiNextOpenVinoSdkLayout
{
    param([string] $Sdk)
    if (Test-Path -LiteralPath (Join-Path $Sdk 'openvino/cmake/OpenVINOConfig.cmake') -PathType Leaf)
    {
        $metadata = @(Get-ChildItem -LiteralPath $Sdk -Directory -Filter 'openvino-*.dist-info')
        if ($metadata.Count -ne 1) { throw 'An extracted OpenVINO wheel must contain exactly one package metadata directory.' }
        return [pscustomobject]@{
            Cmake = Join-Path $Sdk 'openvino/cmake'
            Runtime = Join-Path $Sdk 'openvino/libs'
            Tbb = Join-Path $Sdk 'openvino/libs'
            LicenseRoot = Join-Path $metadata[0].FullName 'licenses'
        }
    }
    return [pscustomobject]@{
        Cmake = Join-Path $Sdk 'runtime/cmake'
        Runtime = Join-Path $Sdk 'runtime/bin/intel64/Release'
        Tbb = Join-Path $Sdk 'runtime/3rdparty/tbb/bin'
        LicenseRoot = $Sdk
    }
}

function Copy-AegiNextWhisperEncoderRuntime
{
    param([string] $Backend, [string] $Sdk, [string] $Destination)
    if ($Backend -eq 'openvino')
    {
        $layout = Get-AegiNextOpenVinoSdkLayout $Sdk
        foreach ($name in @('openvino.dll', 'openvino_ir_frontend.dll', 'openvino_intel_npu_plugin.dll'))
        {
            Copy-Item -LiteralPath (Join-Path $layout.Runtime $name) -Destination $Destination -ErrorAction Stop
        }
        if (Test-Path -LiteralPath $layout.Tbb -PathType Container)
        {
            Get-ChildItem -LiteralPath $layout.Tbb -File -Filter 'tbb*.dll' | Copy-Item -Destination $Destination -ErrorAction Stop
        }
        return
    }

    $libraries = foreach ($directory in @($Sdk, (Join-Path $Sdk 'bin'), (Join-Path $Sdk 'lib')))
    {
        if (Test-Path -LiteralPath $directory -PathType Container)
        {
            Get-ChildItem -LiteralPath $directory -File -Filter '*.dll'
        }
    }
    if (!$libraries) { throw "No FlexML runtime libraries were found under $Sdk." }
    foreach ($library in $libraries)
    {
        $file = Join-Path $Destination $library.Name
        if (Test-Path -LiteralPath $file)
        {
            if ((Get-FileHash -LiteralPath $file).Hash -ne (Get-FileHash -LiteralPath $library.FullName).Hash)
            {
                throw "Conflicting FlexML libraries: $($library.Name)"
            }
            continue
        }
        Copy-Item -LiteralPath $library.FullName -Destination $file -ErrorAction Stop
    }
}

function Add-AegiNextWhisperEncoders
{
    param([string] $RepositoryRoot, [string] $Payload, [string] $RuntimeIdentifier, [string] $Cmake,
        [string[]] $BaseArguments, [string[]] $NativeArguments, [string] $Source, [string] $WorkDirectory, [int] $Jobs)
    $patched = $false
    foreach ($encoder in Get-AegiNextWhisperEncoder $RuntimeIdentifier)
    {
        $backend = $encoder.Backend
        $sdk = Get-AegiNextWhisperEncoderSdk $backend
        if ($backend -ne 'coreml' -and !$sdk)
        {
            Write-Information -InformationAction Continue -MessageData "[publish] Skipping Whisper $backend because its SDK was not configured."
            continue
        }
        if (!$patched)
        {
            $git = Find-AegiNextCommand 'git'
            if (!$git) { throw 'Git is required to apply the Whisper encoder execution checks.' }
            $patch = Join-Path $WorkDirectory 'whisper-encoder.patch'
            $contents = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'whisper-encoder.patch'))
            [IO.File]::WriteAllText($patch, $contents.ReplaceLineEndings("`n"))
            $null = Invoke-AegiNextWhisperCommand $git @('apply', $patch) $Source
            $patched = $true
        }

        $build = Join-Path $WorkDirectory "build-$backend"
        $options = $BaseArguments + @('-B', $build, '-DGGML_METAL=OFF', '-DGGML_VULKAN=OFF', "-DWHISPER_$($backend.ToUpperInvariant())=ON")
        if ($backend -eq 'coreml')
        {
            $options += $NativeArguments + @('-DWHISPER_COREML_ALLOW_FALLBACK=OFF')
            $output = 'bin/whisper-cli'
        }
        else
        {
            $options += (Get-AegiNextWhisperWindowsCompilerArgument) + @("-DAEGINEXT_INFERENCE_INCLUDE=$(Join-Path $RepositoryRoot 'native/shared')")
            $options += if ($backend -eq 'openvino') { "-DOpenVINO_DIR=$((Get-AegiNextOpenVinoSdkLayout $sdk).Cmake)" }
                else { "-DFlexmlRT_DIR=$(Join-Path $sdk 'share/cmake/FlexmlRT')" }
            $output = 'bin/Release/whisper-cli.exe'
        }

        Write-Information -InformationAction Continue -MessageData "[publish] Building Whisper $backend encoder..."
        $null = Invoke-AegiNextWhisperCommand $Cmake $options $WorkDirectory -StreamOutput
        $null = Invoke-AegiNextWhisperCommand $Cmake @('--build', $build, '--config', 'Release', '--target', 'whisper-cli', '--parallel', "$Jobs") $WorkDirectory -StreamOutput
        $target = Join-Path $Payload $encoder.RelativePath
        $directory = Split-Path $target
        [IO.Directory]::CreateDirectory($directory) | Out-Null
        Copy-Item -LiteralPath (Join-Path $build $output) -Destination $target -ErrorAction Stop
        if ($sdk)
        {
            Copy-AegiNextWhisperEncoderRuntime -Backend $backend -Sdk $sdk -Destination $directory
        }
        $encoder
    }
}

function Assert-AegiNextWhisperEncoderMetadata
{
    param([object] $Manifest, [string] $Payload, [Collections.Generic.HashSet[string]] $Expected)
    $encoders = @()
    if ($Manifest.Whisper.PSObject.Properties['Encoders'])
    {
        $encoders = @($Manifest.Whisper.Encoders)
    }
    $matched = 0
    foreach ($definition in Get-AegiNextWhisperEncoder $Manifest.RuntimeIdentifier)
    {
        $path = $definition.RelativePath
        if (!$Expected.Contains((Join-Path $Payload $path))) { continue }
        $matched++
        if ($path -cnotin $Manifest.Tools -or
            @($encoders | Where-Object { $_.Backend -ceq $definition.Backend -and $_.RelativePath -ceq $path }).Count -ne 1 -or
            @($Manifest.ToolVersions | Where-Object {
                $_.Name -ceq "whisper-cli-$($definition.Backend)" -and $_.Path -ceq $path -and $_.Version -ceq $Manifest.Whisper.Version
            }).Count -ne 1)
        {
            throw 'The Whisper encoder does not match its package metadata.'
        }
    }
    if ($matched -ne $encoders.Count) { throw 'The Whisper encoder does not match its package metadata.' }
}
