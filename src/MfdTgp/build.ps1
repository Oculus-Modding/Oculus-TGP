param(
    [string]$GameDir = "D:\SteamLibrary\steamapps\common\Nuclear Option",
    [string]$UnityPath = "C:\Program Files\Unity\Hub\Editor\6000.3.28f1\Editor\Unity.exe",
    [string]$Configuration = "Release",
    [ValidateSet("D3D11", "Vulkan")]
    [string]$GraphicsApi = "D3D11",
    [switch]$SkipShader,
    [switch]$Install
)

$ErrorActionPreference = "Stop"

$workspace = Split-Path $PSScriptRoot -Parent
$shaderProject = Join-Path $workspace "MfdTgpShader"
$isVulkan = $GraphicsApi -eq "Vulkan"
$packageVersion = "0.1.0"

if ($isVulkan) {
    $shaderFolder = "Build-Vulkan"
    $shaderMethod = "BuildMfdTgpBundle.BuildVulkan"
    $shaderLogName = "build-shader-vulkan.log"
    $packageName = "MfdTgp-Vulkan-$packageVersion"
} else {
    $shaderFolder = "Build"
    $shaderMethod = "BuildMfdTgpBundle.BuildD3D11"
    $shaderLogName = "build-shader.log"
    $packageName = "MfdTgp-$packageVersion"
}

$shaderBundle = Join-Path $shaderProject "$shaderFolder\mfdtgp"
$shaderLog = Join-Path $shaderProject $shaderLogName
$project = Join-Path $PSScriptRoot "MfdTgp.csproj"
$distRoot = Join-Path $workspace "dist"
$packageDir = Join-Path $distRoot $packageName
$pluginDir = Join-Path $packageDir "BepInEx\plugins\MfdTgp"
$zipPath = Join-Path $distRoot ($packageName + ".zip")

function Find-MSBuild {
    $vswhere = "C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere) {
        $install = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -property installationPath
        if ($install) {
            $candidate = Join-Path $install "MSBuild\Current\Bin\MSBuild.exe"
            if (Test-Path $candidate) { return $candidate }
        }
    }

    $fallbacks = @(
        "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe",
        "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe"
    )
    foreach ($candidate in $fallbacks) {
        if (Test-Path $candidate) { return $candidate }
    }

    throw "MSBuild.exe was not found. Install Visual Studio with the .NET desktop workload."
}

if (-not $SkipShader) {
    if (-not (Test-Path $UnityPath)) {
        throw "Unity was not found at $UnityPath. Pass -UnityPath or use -SkipShader with an existing bundle."
    }

    Write-Host "Building $GraphicsApi shader bundle..."
    $env:UNITY_SHADER_COMPILER_TASK_TIMEOUT_MINUTES = "45"
    $unityProcess = Start-Process -FilePath $UnityPath -Wait -PassThru -ArgumentList @(
        "-batchmode",
        "-quit",
        "-projectPath", "`"$shaderProject`"",
        "-executeMethod", $shaderMethod,
        "-logFile", "`"$shaderLog`""
    )

    if ($unityProcess.ExitCode -ne 0) {
        throw "Shader bundle build failed with exit code $($unityProcess.ExitCode). Check $shaderLog."
    }

    if (-not (Test-Path $shaderBundle)) {
        throw "Shader bundle build did not produce $shaderBundle. Check $shaderLog."
    }
    if (Select-String -Path $shaderLog -Pattern 'Shader error in' -Quiet) {
        throw "Shader compilation reported errors. Check $shaderLog."
    }
}

if (-not (Test-Path $shaderBundle)) {
    throw "Shader bundle not found at $shaderBundle. Run without -SkipShader first."
}

$msbuild = Find-MSBuild
Write-Host "Building plugin with $msbuild ..."
$outputFolder = "bin\$Configuration"
$msbuildArgs = @(
    $project,
    "/t:Rebuild",
    "/p:Configuration=$Configuration",
    "/p:GameDir=$GameDir",
    "/p:OutputPath=$outputFolder\",
    "/v:minimal",
    "/nologo"
)
& $msbuild @msbuildArgs
if ($LASTEXITCODE -ne 0) {
    throw "Plugin build failed with exit code $LASTEXITCODE."
}

$pluginDll = Join-Path $PSScriptRoot "$outputFolder\MfdTgp.dll"
if (-not (Test-Path $pluginDll)) {
    throw "Plugin DLL not found at $pluginDll."
}

if (Test-Path $packageDir) {
    Remove-Item $packageDir -Recurse -Force
}

New-Item -ItemType Directory -Force -Path $pluginDir | Out-Null
Copy-Item $pluginDll (Join-Path $pluginDir "MfdTgp.dll") -Force
Copy-Item $shaderBundle (Join-Path $pluginDir "mfdtgp.bundle") -Force
Copy-Item (Join-Path $PSScriptRoot "README.md") (Join-Path $packageDir "README.md") -Force

if ($Install) {
    $installDir = Join-Path $GameDir "BepInEx\plugins\MfdTgp"
    New-Item -ItemType Directory -Force -Path $installDir | Out-Null
    Copy-Item (Join-Path $pluginDir "MfdTgp.dll") $installDir -Force
    Copy-Item (Join-Path $pluginDir "mfdtgp.bundle") $installDir -Force
    Write-Host "Installed $packageName to $installDir"
}

if (Test-Path $zipPath) {
    Remove-Item $zipPath -Force
}
Compress-Archive -Path (Join-Path $packageDir "*") -DestinationPath $zipPath -Force

Write-Host ""
Write-Host "Package: $zipPath"
Write-Host "Folder:  $packageDir"
