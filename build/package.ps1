param(
    [string]$Version = "",
    [string]$Configuration = "Release",
    [string]$OutputDir,
    [switch]$SkipPublish
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
if (-not $OutputDir) {
    $OutputDir = Join-Path $root "artifacts"
}

if (-not $Version) {
    $propsPath = Join-Path $root "Directory.Build.props"
    if (Test-Path -LiteralPath $propsPath) {
        [xml]$props = Get-Content -LiteralPath $propsPath
        $Version = @($props.Project.PropertyGroup.Version | Where-Object { $_ })[0]
    }
    if (-not $Version) { $Version = "0.0.0" }
}

$publishDir = Join-Path $root "artifacts\publish"
$project = Join-Path $root "src\MechCtrl.EcProbe\MechCtrl.EcProbe.csproj"

Write-Host "=== MechCtrl 打包 ===" -ForegroundColor Cyan
Write-Host "版本:      $Version"
Write-Host "配置:      $Configuration"
Write-Host "输出目录:  $OutputDir"

$procs = Get-Process MechCtrl.EcProbe -ErrorAction SilentlyContinue
if ($procs) {
    Write-Host "关闭正在运行的 MechCtrl..." -ForegroundColor Yellow
    $procs | Stop-Process -Force
    Start-Sleep -Seconds 2
}

if (-not $SkipPublish) {
    if (Test-Path $publishDir) {
        Remove-Item $publishDir -Recurse -Force
    }

    Write-Host "`n=== 发布 ===" -ForegroundColor Cyan
    dotnet publish $project `
        -c $Configuration `
        -r win-x64 `
        -p:Platform=x64 `
        --self-contained false `
        -p:Version=$Version `
        -o $publishDir

    if ($LASTEXITCODE -ne 0) {
        throw "发布失败"
    }

    $buildDir = (dotnet msbuild $project -p:Platform=x64 -p:Configuration=$Configuration -getProperty:TargetDir --nologo).Trim().TrimEnd('\')
    if (-not $buildDir -or -not (Test-Path -LiteralPath $buildDir)) {
        throw "无法解析 XAML 源目录(TargetDir):'$buildDir'"
    }
    Write-Host "  XAML 源目录: $buildDir"
    $xamlArtifacts = @("*.xbf", "*.pri")

    foreach ($pattern in $xamlArtifacts) {
        Get-ChildItem $buildDir -Filter $pattern -ErrorAction SilentlyContinue | ForEach-Object {
            Copy-Item $_.FullName -Destination $publishDir -Force
            Write-Host "  补齐 $($_.Name)"
        }
    }

    $subDirs = Get-ChildItem $buildDir -Directory -ErrorAction SilentlyContinue
    foreach ($dir in $subDirs) {
        $targetDir = Join-Path $publishDir $dir.Name
        if (-not (Test-Path $targetDir)) {
            New-Item -ItemType Directory -Path $targetDir -Force | Out-Null
        }

        Get-ChildItem $dir.FullName -Include "*.xbf","*.pri" -Recurse -ErrorAction SilentlyContinue | ForEach-Object {
            $relative = $_.FullName.Substring($buildDir.Length + 1)
            $target = Join-Path $publishDir $relative
            $targetParent = Split-Path $target -Parent
            if (-not (Test-Path $targetParent)) {
                New-Item -ItemType Directory -Path $targetParent -Force | Out-Null
            }
            Copy-Item $_.FullName -Destination $target -Force
            Write-Host "  补齐 $relative"
        }
    }

    $driverSrc = Join-Path $root "assets\driver"
    $driverDst = Join-Path $publishDir "driver"
    if (Test-Path $driverSrc) {
        if (-not (Test-Path $driverDst)) { New-Item -ItemType Directory -Path $driverDst -Force | Out-Null }
        Copy-Item "$driverSrc\*" -Destination $driverDst -Force
        Write-Host "  补齐 driver 组件"
    }
}

$sizeMb = [math]::Round(((Get-ChildItem $publishDir -Recurse -File | Measure-Object Length -Sum).Sum / 1MB), 2)
$fileCount = (Get-ChildItem $publishDir -Recurse -File).Count
Write-Host "发布产物: $sizeMb MB / $fileCount 个文件"

$iscc = @(
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe",
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
    (Join-Path $env:LOCALAPPDATA "Inno Setup 6\ISCC.exe")
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $iscc) {
    Write-Host "`n未找到 Inno Setup 6。" -ForegroundColor Red
    Write-Host "安装: winget install JRSoftware.InnoSetup"
    Write-Host "发布产物已就绪，可手动打包: $publishDir"
    exit 1
}

Write-Host "`n=== 编译安装包 ===" -ForegroundColor Cyan

New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null

& $iscc `
    "/DAppVersion=$Version" `
    "/DSourceDir=$publishDir" `
    "/DOutputDir=$OutputDir" `
    (Join-Path $PSScriptRoot "installer.iss")

if ($LASTEXITCODE -ne 0) {
    throw "Inno Setup 编译失败"
}

$setup = Get-ChildItem $OutputDir -Filter "MechCtrl-*-setup.exe" |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 1

if ($setup) {
    $setupMb = [math]::Round($setup.Length / 1MB, 2)
    Write-Host "`n=== 完成 ===" -ForegroundColor Green
    Write-Host "安装包: $($setup.FullName)"
    Write-Host "体积:   $setupMb MB"
}
