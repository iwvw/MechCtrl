param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug",
    [switch]$SkipBuild,
    [switch]$SkipTest,
    [switch]$Hardware,
    [switch]$WarnAsError
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

$projects = @(
    "src/MechCtrl.Hardware/MechCtrl.Hardware.csproj",
    "src/MechCtrl.EcProbe.Cli/MechCtrl.EcProbe.Cli.csproj",
    "src/MechCtrl.Burn/MechCtrl.Burn.csproj",
    "src/MechCtrl.LhmTest/MechCtrl.LhmTest.csproj",
    "src/MechCtrl.EcProbe/MechCtrl.EcProbe.csproj",
    "src/MechCtrl.Tests/MechCtrl.Tests.csproj"
)

$failures = [System.Collections.Generic.List[string]]::new()
$skipped = [System.Collections.Generic.List[string]]::new()

Push-Location $root
try {
    Write-Host "=== MechCtrl 验证 ($Configuration) ===" -ForegroundColor Cyan

    if (-not $SkipBuild) {
        foreach ($p in $projects) {
            Write-Host "[L1 build] $p" -ForegroundColor Cyan
            $buildArgs = @("-c", $Configuration, "-p:Platform=x64", "--nologo", "-v", "m")
            if ($WarnAsError) { $buildArgs += "-p:TreatWarningsAsErrors=true" }
            dotnet build $p @buildArgs
            if ($LASTEXITCODE -ne 0) { $failures.Add("build:$p") }
        }
    }
    else {
        $skipped.Add("build")
    }

    if (-not $SkipTest) {
        if ($failures.Count -eq 0) {
            Write-Host "[L2 test] MechCtrl.Tests" -ForegroundColor Cyan
            dotnet test "src/MechCtrl.Tests/MechCtrl.Tests.csproj" -c $Configuration -p:Platform=x64 --nologo
            if ($LASTEXITCODE -ne 0) { $failures.Add("test:MechCtrl.Tests") }
        }
        else {
            $skipped.Add("test(编译未通过)")
        }
    }
    else {
        $skipped.Add("test")
    }

    if ($Hardware) {
        $isAdmin = ([Security.Principal.WindowsPrincipal] [Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltinRole]::Administrator)
        if (-not $isAdmin) {
            Write-Warning "[L3 hardware] 未以管理员运行,跳过 EC 探针(需管理员访问 \\.\ACPIDriver)"
            $skipped.Add("hardware(非管理员)")
        }
        else {
            $exe = Get-ChildItem -Path "src/MechCtrl.EcProbe.Cli/bin" -Recurse -Filter "MechCtrl.EcProbe.Cli.exe" -ErrorAction SilentlyContinue |
                Sort-Object LastWriteTime -Descending | Select-Object -First 1
            if (-not $exe) {
                Write-Warning "[L3 hardware] 未找到 CLI 产物,跳过"
                $skipped.Add("hardware(无 CLI 产物)")
            }
            else {
                Write-Host "[L3 hardware] ecdump(只读)" -ForegroundColor Cyan
                $out = & $exe.FullName "ecdump" 2>&1
                $code = $LASTEXITCODE
                $out | Select-Object -Last 6
                if ($code -ne 0) { $failures.Add("hardware:ecdump(exit=$code)") }
            }
        }
    }
    else {
        $skipped.Add("hardware(未指定 -Hardware)")
    }
}
finally {
    Pop-Location
}

Write-Host ""
if ($failures.Count -eq 0) {
    Write-Host "验证通过" -ForegroundColor Green
    if ($skipped.Count -gt 0) { Write-Host ("跳过: " + ($skipped -join ", ")) -ForegroundColor Yellow }
    exit 0
}
else {
    Write-Host ("验证失败: " + ($failures -join ", ")) -ForegroundColor Red
    exit 1
}
