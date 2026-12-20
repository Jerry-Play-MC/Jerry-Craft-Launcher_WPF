#requires -Version 5.1
<#
    编译 Jerry Craft Launcher 的脚本。

    默认流程（与手工发布流程一致）：
      1. 编译工作区源码 Debug；
      2. 把新项目源码同步到 VS 工作副本；
      3. 编译 VS 工作副本 Debug；
      4. 编译 VS 工作副本 Release x86 到 bin\x86\Release_buildcheck（不碰正在运行的 Release）。

    如果 Visual Studio 的 MSBuild 暂时不可用（例如 VS 正在更新），脚本会自动改用
    dotnet SDK 自带的 MSBuild，并临时注入 SDK 的 WPF 编译 targets 来完成 WPF 编译。
    此兼容模式会禁用 Fody/Costura 打包（它只能运行在 .NET Framework MSBuild 下），
    仅用于 VS 更新期间编译验证/测试；VS 恢复后脚本会自动回到正常模式。

    用法：
      powershell -ExecutionPolicy Bypass -File .\build.ps1
      powershell -ExecutionPolicy Bypass -File .\build.ps1 -DeployRelease
        关闭正在运行的启动器后，把 Release x86 直接生成到 bin\x86\Release。
      powershell -ExecutionPolicy Bypass -File .\build.ps1 -NoSync
      powershell -ExecutionPolicy Bypass -File .\build.ps1 -ForceDotnet
#>
param(
    [switch]$DeployRelease,
    [switch]$NoSync,
    [switch]$ForceDotnet
)

$ErrorActionPreference = 'Stop'
$DefaultVsCopy = 'D:\Program\Visual_Studio\Items\Jerry Craft Launcher .NET Framework 4.5 WPF'
$DefaultSource = 'D:\WindowsApp\DSH\Data\Jerry Craft Launcher代码维护\新项目源代码（正在维护）'
# 从 VS 工作副本里运行 build.ps1 时，仍以新项目源码目录为同步源。
if ([string]::Equals($PSScriptRoot.TrimEnd('\'), $DefaultVsCopy, [System.StringComparison]::OrdinalIgnoreCase)) {
    $Source = $DefaultSource
}
else {
    $Source = $PSScriptRoot
}
$VsCopy = $DefaultVsCopy
$ProjectFileName = 'Jerry Craft Launcher .NET Framework 4.5 WPF.csproj'
$Project = Join-Path $Source $ProjectFileName
$VsProject = Join-Path $VsCopy $ProjectFileName
$ReferenceDir = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.5'

if (-not (Test-Path -LiteralPath $Project)) {
    throw "找不到项目文件：$Project"
}

function Write-Step([string]$Message) {
    Write-Host ""
    Write-Host "== $Message" -ForegroundColor Cyan
}

function Invoke-Native {
    param(
        [Parameter(Mandatory = $true)][string]$Exe,
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [Parameter(Mandatory = $true)][string]$What
    )

    $oldEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $output = & $Exe @Arguments 2>&1 | Out-String
    $code = $LASTEXITCODE
    $ErrorActionPreference = $oldEap

    if ($code -ne 0) {
        $lines = @($output -split "`r?`n")
        $errors = @($lines | Where-Object {
            $_ -match ': error' -or $_ -match 'error [A-Z]+\d+' -or $_ -match 'error MSB'
        } | Select-Object -Last 15)
        if ($errors.Count -gt 0) {
            $errors | ForEach-Object { Write-Host $_ -ForegroundColor Red }
        }
        else {
            $lines | Select-Object -Last 20 | ForEach-Object { Write-Host $_ -ForegroundColor Red }
        }
        throw "$What 失败（退出码 $code）"
    }
}

function Test-MsBuildUsable([string]$Path) {
    if ([string]::IsNullOrEmpty($Path) -or -not (Test-Path -LiteralPath $Path)) { return $false }

    $oldEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $null = & $Path /version 2>&1
    $code = $LASTEXITCODE
    $ErrorActionPreference = $oldEap
    return ($code -eq 0)
}

function Find-VsMsBuild {
    $candidates = New-Object System.Collections.Generic.List[string]

    $known = 'D:\Program\Visual_Studio\VS2026\MSBuild\Current\Bin\MSBuild.exe'
    if (Test-Path -LiteralPath $known) { $candidates.Add($known) }

    $vswhere = 'C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path -LiteralPath $vswhere) {
        $oldEap = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        $roots = & $vswhere -all -products * -property installationPath 2>$null
        $ErrorActionPreference = $oldEap
        if ($roots) {
            foreach ($root in @($roots)) {
                $p = Join-Path $root 'MSBuild\Current\Bin\MSBuild.exe'
                if ((Test-Path -LiteralPath $p) -and -not $candidates.Contains($p)) { $candidates.Add($p) }
            }
        }
    }

    try {
        $where = (& where.exe MSBuild.exe 2>$null)
        if ($where) {
            foreach ($p in @($where)) {
                if ((Test-Path -LiteralPath $p) -and -not $candidates.Contains($p)) { $candidates.Add($p) }
            }
        }
    } catch { }

    foreach ($c in $candidates) {
        if (Test-MsBuildUsable $c) { return $c }
    }
    return $null
}

function Get-DotnetWpfFallback {
    $oldEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $sdks = & dotnet --list-sdks 2>$null
    $ErrorActionPreference = $oldEap
    if (-not $sdks) { throw '找不到 dotnet SDK，无法使用兼容编译模式。' }

    $sdkList = @($sdks)
    for ($i = $sdkList.Count - 1; $i -ge 0; $i--) {
        $line = [string]$sdkList[$i]
        if ($line -match '^(\S+)\s+\[(.+)\]$') {
            $version = $Matches[1]
            $base = $Matches[2]
            $sdkDir = Join-Path $base $version
            $winfx = Join-Path $sdkDir 'Sdks\Microsoft.NET.Sdk.WindowsDesktop\targets\Microsoft.WinFX.targets'
            if (Test-Path -LiteralPath $winfx) {
                return @{ Dotnet = 'dotnet'; SdkDir = $sdkDir; WinFX = $winfx }
            }
        }
    }
    throw '找不到带 WindowsDesktop/WPF targets 的 .NET SDK。'
}

function New-FallbackTargetsFile([string]$WinFxTargets) {
    $targetsFile = Join-Path $env:TEMP 'jcl_wpf_import.targets'
    $content = '<Project>' + "`r`n" +
               '  <ItemGroup><Reference Include="System.Web" /></ItemGroup>' + "`r`n" +
               '  <Import Project="' + $WinFxTargets + '" />' + "`r`n" +
               '</Project>'
    Set-Content -LiteralPath $targetsFile -Value $content -Encoding UTF8
    return $targetsFile
}

function Invoke-ProjectBuild {
    param(
        [string]$InputProject,
        [string]$Configuration,
        [string]$Platform,
        [string]$OutputPath,
        [bool]$Fallback,
        [hashtable]$DotnetInfo,
        [string]$TargetsFile
    )

    $msBuildArgs = @(
        $InputProject,
        $(if ($Fallback) { '/t:Rebuild' } else { '/t:Build' }),
        "/p:Configuration=$Configuration",
        "/p:Platform=$Platform",
        '/v:m',
        '/nologo',
        '/nr:false'
    )
    if (-not [string]::IsNullOrEmpty($OutputPath)) {
        $msBuildArgs += "/p:OutputPath=$OutputPath"
    }

    if ($Fallback) {
        if (-not (Test-Path -LiteralPath $ReferenceDir)) {
            throw "找不到 .NET Framework 4.5 引用程序集目录：$ReferenceDir"
        }
        $msBuildArgs += "/p:CustomAfterMicrosoftCommonTargets=$TargetsFile"
        $msBuildArgs += "/p:TargetFrameworkDirectory=$ReferenceDir"
        $msBuildArgs += '/p:IncludePackageReferencesDuringMarkupCompilation=false'
        $msBuildArgs += '/p:DisableFody=true'

        Write-Host "  [dotnet MSBuild 兼容模式] $Configuration | $Platform" -ForegroundColor DarkYellow
        Invoke-Native -Exe 'dotnet' -Arguments (@('msbuild') + $msBuildArgs) -What "编译 $InputProject ($Configuration/$Platform)"
    }
    else {
        Write-Host "  [Visual Studio MSBuild] $Configuration | $Platform" -ForegroundColor DarkGray
        Invoke-Native -Exe $script:MsBuildExe -Arguments $msBuildArgs -What "编译 $InputProject ($Configuration/$Platform)"
    }
}

# ---------- 选择 MSBuild ----------
$script:MsBuildExe = $null
$fallback = $false
$dotnetInfo = $null
$fallbackTargets = $null

if (-not $ForceDotnet) {
    $script:MsBuildExe = Find-VsMsBuild
}

if ($null -ne $script:MsBuildExe) {
    Write-Host "使用 Visual Studio MSBuild：$($script:MsBuildExe)" -ForegroundColor Green
}
else {
    $fallback = $true
    $dotnetInfo = Get-DotnetWpfFallback
    $fallbackTargets = New-FallbackTargetsFile $dotnetInfo.WinFX
    Write-Host 'Visual Studio MSBuild 当前不可用（可能 VS 正在更新），改用 dotnet MSBuild 兼容模式。' -ForegroundColor Yellow
    Write-Host "  dotnet SDK：$($dotnetInfo.SdkDir)" -ForegroundColor DarkYellow
    Write-Host '  注意：兼容模式禁用 Fody/Costura 打包，仅用于 VS 更新期间编译验证/测试。' -ForegroundColor Yellow
}

# ---------- 1. 工作区 Debug ----------
Write-Step '1/4 编译工作区源码 Debug'
Invoke-ProjectBuild -InputProject $Project -Configuration 'Debug' -Platform 'AnyCPU' -OutputPath '' `
    -Fallback $fallback -DotnetInfo $dotnetInfo -TargetsFile $fallbackTargets

# ---------- 2. 同步到 VS 工作副本 ----------
if (-not $NoSync) {
    Write-Step '2/4 同步新项目源码到 VS 工作副本'
    if (-not (Test-Path -LiteralPath $VsCopy)) {
        throw "找不到 VS 工作副本目录：$VsCopy"
    }

    $oldEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    & robocopy $Source $VsCopy /E /XD bin obj .vs /XF *.bat *.txt /NFL /NDL /NJH /NJS /NP | Out-Null
    $rc = $LASTEXITCODE
    $ErrorActionPreference = $oldEap
    if ($rc -ge 8) { throw "robocopy 同步失败（退出码 $rc）" }
    Write-Host '同步完成。' -ForegroundColor DarkGray
}
else {
    Write-Host '已指定 -NoSync，跳过源码同步。' -ForegroundColor DarkGray
}

if (-not (Test-Path -LiteralPath $VsProject)) {
    throw "找不到 VS 工作副本项目文件：$VsProject"
}

# ---------- 3. VS 工作副本 Debug ----------
Write-Step '3/4 编译 VS 工作副本 Debug'
Invoke-ProjectBuild -InputProject $VsProject -Configuration 'Debug' -Platform 'AnyCPU' -OutputPath '' `
    -Fallback $fallback -DotnetInfo $dotnetInfo -TargetsFile $fallbackTargets

# ---------- 4. VS 工作副本 Release x86 ----------
$releaseOutput = if ($DeployRelease) { 'bin\x86\Release' } else { 'bin\x86\Release_buildcheck' }
Write-Step "4/4 编译 VS 工作副本 Release x86 -> $releaseOutput"
Invoke-ProjectBuild -InputProject $VsProject -Configuration 'Release' -Platform 'x86' -OutputPath $releaseOutput `
    -Fallback $fallback -DotnetInfo $dotnetInfo -TargetsFile $fallbackTargets

$releaseExe = Join-Path $VsCopy (Join-Path $releaseOutput 'Jerry_Craft_Launcher.NET_Framework_4._5_WPF.exe')
Write-Host ""
Write-Host '编译完成。' -ForegroundColor Green
if (Test-Path -LiteralPath $releaseExe) {
    $info = Get-Item -LiteralPath $releaseExe
    Write-Host "Release 输出：$releaseExe ($($info.Length) bytes, $($info.LastWriteTime))"
}
if ($fallback) {
    Write-Host '本次为 dotnet MSBuild 兼容模式，没有执行 Costura/Fody 打包；VS 更新完成后再次运行本脚本即可恢复正常打包。' -ForegroundColor Yellow
}
