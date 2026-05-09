$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$appProject = Join-Path $root "apps\DockDemo\LiquidGlassForPC.Demo.csproj"
$nativeSource = Join-Path $root "src\LiquidGlassForPC.Native\dcomp_host_presenter.cpp"
$nativeDll = Join-Path $root "DcompHostPresenter.dll"
$releaseDir = Join-Path $root "release"
$releaseExe = Join-Path $releaseDir "LiquidGlassForPCDemo.exe"

function Find-Cl {
    $cmd = Get-Command cl.exe -ErrorAction SilentlyContinue
    if ($cmd) {
        return $cmd.Source
    }

    $candidates = @(
        "${env:ProgramFiles(x86)}\Microsoft Visual Studio\18\BuildTools\VC\Tools\MSVC",
        "${env:ProgramFiles(x86)}\Microsoft Visual Studio\18\Community\VC\Tools\MSVC",
        "${env:ProgramFiles}\Microsoft Visual Studio\18\Community\VC\Tools\MSVC",
        "${env:ProgramFiles(x86)}\Microsoft Visual Studio\2022\BuildTools\VC\Tools\MSVC",
        "${env:ProgramFiles(x86)}\Microsoft Visual Studio\2022\Community\VC\Tools\MSVC",
        "${env:ProgramFiles}\Microsoft Visual Studio\2022\Community\VC\Tools\MSVC"
    )

    foreach ($base in $candidates) {
        if (!(Test-Path $base)) {
            continue
        }

        $cl = Get-ChildItem -Path $base -Recurse -Filter cl.exe -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match "\\bin\\Hostx64\\x64\\cl.exe$" } |
            Sort-Object FullName -Descending |
            Select-Object -First 1
        if ($cl) {
            return $cl.FullName
        }
    }

    return $null
}

function Invoke-NativeBuild {
    $cl = Find-Cl
    if (!$cl) {
        Write-Host "cl.exe was not found. Open x64 Native Tools Command Prompt for VS or run vcvars64.bat, then rerun build.ps1."
        exit 1
    }

    Write-Host "Building native DirectComposition presenter:"
    Write-Host $cl

    Push-Location $root
    try {
        Remove-Item -Force $nativeDll, "DcompHostPresenter.exp", "DcompHostPresenter.lib" -ErrorAction SilentlyContinue
        & $cl /nologo /LD /EHsc /std:c++17 /DUNICODE /D_UNICODE /DWIN32_LEAN_AND_MEAN /DNOMINMAX `
            $nativeSource `
            /Fe:$nativeDll `
            /link d3d11.lib d3dcompiler.lib dxgi.lib dcomp.lib user32.lib ole32.lib
        if ($LASTEXITCODE -ne 0) {
            exit $LASTEXITCODE
        }

        if (!(Test-Path $nativeDll)) {
            Write-Host "Native build did not produce:"
            Write-Host $nativeDll
            exit 1
        }
    }
    finally {
        Pop-Location
    }
}

function Stop-ExistingReleaseProcess {
    if (!(Test-Path $releaseExe)) {
        return
    }

    $target = [IO.Path]::GetFullPath($releaseExe)
    $processes = Get-Process -Name "LiquidGlassForPCDemo" -ErrorAction SilentlyContinue
    foreach ($process in $processes) {
        $processPath = $null
        try {
            $processPath = $process.Path
        } catch {
        }

        if ([string]::IsNullOrWhiteSpace($processPath)) {
            try {
                $processPath = $process.MainModule.FileName
            } catch {
            }
        }

        if (![string]::IsNullOrWhiteSpace($processPath)) {
            $candidate = [IO.Path]::GetFullPath($processPath)
            if (![string]::Equals($candidate, $target, [StringComparison]::OrdinalIgnoreCase)) {
                continue
            }

            Write-Host "Stopping running release executable:"
            Write-Host $candidate
            Stop-Process -Id $process.Id -Force -ErrorAction Stop
            try {
                Wait-Process -Id $process.Id -Timeout 5 -ErrorAction SilentlyContinue
            } catch {
            }
        }
    }
}

function Remove-ReleaseDirectory {
    for ($attempt = 1; $attempt -le 3; $attempt++) {
        try {
            if (Test-Path $releaseDir) {
                Remove-Item -Recurse -Force $releaseDir -ErrorAction Stop
            }
            return
        } catch {
            Stop-ExistingReleaseProcess
            if ($attempt -eq 3) {
                throw
            }

            Start-Sleep -Milliseconds 500
        }
    }
}

Invoke-NativeBuild

Stop-ExistingReleaseProcess
Remove-ReleaseDirectory

dotnet publish $appProject `
    -c Release `
    -p:Platform=x64 `
    -r win-x64 `
    --self-contained true `
    -p:WindowsPackageType=None `
    -p:EnableMsixTooling=false `
    -p:EnableCoreMrtTooling=false `
    -p:ExpandPriResources=false `
    -p:AppxGeneratePriEnabled=false `
    -p:WindowsAppSDKSingleFileVerifyConfiguration=false `
    -p:WindowsAppSdkUndockedRegFreeWinRTInitialize=true `
    -p:GenerateAppxPackageOnBuild=false `
    -p:AppxPackageSigningEnabled=false `
    -p:PublishSingleFile=true `
    -p:IncludeAllContentForSelfExtract=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:PublishTrimmed=false `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $releaseDir

if (!(Test-Path $releaseExe)) {
    Write-Host "Release executable was not found at:"
    Write-Host $releaseExe
    exit 1
}

Get-ChildItem -Path $releaseDir -Force |
    Where-Object { $_.FullName -ne $releaseExe } |
    Remove-Item -Recurse -Force -ErrorAction SilentlyContinue

Remove-Item -Force $nativeDll, (Join-Path $root "DcompHostPresenter.exp"), (Join-Path $root "DcompHostPresenter.lib") -ErrorAction SilentlyContinue

$hash = Get-FileHash -Algorithm SHA256 $releaseExe
Write-Host ""
Write-Host "Release executable:"
Write-Host $releaseExe
Write-Host ("SHA256: " + $hash.Hash)
