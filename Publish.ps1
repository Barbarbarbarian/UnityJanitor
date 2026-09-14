#!/usr/bin/env pwsh
<#
.SYNOPSIS
    发布 UnityJanitor（Avalonia GUI）win-x64 self-contained 单文件产物。

.PARAMETER Version
    版本号，格式 x.y.z（如 0.1.0）。可选，默认从 Directory.Build.props 读取。
#>
[CmdletBinding()]
param(
    [string]$Version
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

# ── 版本号：参数 > Directory.Build.props ──
if (-not $Version) {
    $buildProps = Join-Path $root "Directory.Build.props"
    if (Test-Path $buildProps) {
        $Version = (dotnet msbuild $buildProps -getProperty:Version 2>$null).Trim()
    }
}

if ($Version -match '^v?\d+\.\d+\.\d+$') {
    $Version = $Version -replace '^v', ''
} else {
    Write-Error "版本号格式错误: '$Version'，期望 x.y.z（如 0.1.0）或 vx.y.z"
    exit 1
}

# ── RID 固定 win-x64 ──
# 本工具为 Windows 专属（回收站用 Microsoft.VisualBasic.FileIO、硬链接用 CreateHardLink P/Invoke），
# 发布其他平台产物无意义，不做 RID 自动检测。
$rid = 'win-x64'

# 单项目：Avalonia 不支持 Native AOT，走 self-contained 单文件（非 AOT）
$projects = @(
    @{ Name = 'UnityJanitor.App'; Path = 'UnityJanitor.App/UnityJanitor.App.csproj'; Exe = 'UnityJanitor'; Tfm = 'net8.0' }
)

$publishDir    = Join-Path $root 'Publish'
$versionDir    = Join-Path $publishDir $Version
$latestDir     = Join-Path $publishDir 'Latest'
$ridVersionDir = Join-Path $versionDir $rid
$ridLatestDir  = Join-Path $latestDir $rid

$stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
$successCount = 0
$failCount = 0

Write-Host "=== $rid ===" -ForegroundColor Cyan

foreach ($proj in $projects) {
    $projPath = Join-Path $root $proj.Path
    $label = "$($proj.Name) ($rid)"

    Write-Host "  发布 $label ..." -NoNewline

    try {
        dotnet publish $projPath -c Release -r $rid --self-contained true `
            -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
            --nologo -v quiet 2>$null
        if ($LASTEXITCODE -ne 0) {
            throw "dotnet publish 返回退出码 $LASTEXITCODE"
        }

        # 定位产物目录
        $publishOutput = Join-Path $root (Split-Path $proj.Path -Parent) |
                         Join-Path -ChildPath "bin/Release/$($proj.Tfm)/$rid/publish"
        $exeName = "$($proj.Exe).exe"
        $exePath = Join-Path $publishOutput $exeName

        if (-not (Test-Path $exePath)) {
            throw "未找到产物: $exePath"
        }

        # 复制到版本目录和 Latest 目录
        foreach ($dest in @($ridVersionDir, $ridLatestDir)) {
            New-Item -ItemType Directory -Path $dest -Force | Out-Null
            Copy-Item $exePath $dest -Force
        }

        $size = (Get-Item $exePath).Length
        $sizeMB = [math]::Round($size / 1MB, 1)
        Write-Host " OK ($sizeMB MB)" -ForegroundColor Green
        $successCount++
    }
    catch {
        Write-Host " 失败" -ForegroundColor Red
        Write-Host "    $_" -ForegroundColor Red
        $failCount++
    }
}

$stopwatch.Stop()

Write-Host "`n--- 构建摘要 ---" -ForegroundColor Yellow
Write-Host "  版本:   $Version"
Write-Host "  RID:    $rid"
Write-Host "  成功:   $successCount"
if ($failCount -gt 0) {
    Write-Host "  失败:   $failCount" -ForegroundColor Red
}
Write-Host "  耗时:   $([math]::Round($stopwatch.Elapsed.TotalSeconds, 1))s"
Write-Host "  产物:   $ridVersionDir"
Write-Host "  Latest: $ridLatestDir"

if ($failCount -gt 0) { exit 1 }
